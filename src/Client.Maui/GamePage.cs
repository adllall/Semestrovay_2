using Kotiki.Client;
using Kotiki.Protocol;
using Effect = Kotiki.Protocol.Effect;// различает доборо взрыв и тд

namespace Kotiki.Maui;

internal sealed class GamePage : ContentPage // готовый тип страницы maui
{
    private readonly Session session;  // обьект текущего клиеентского сеанса
    private readonly Entry nick = Input("Никнейм", Display.Setting("NICK"));
    private readonly Entry email = Input(PlayerEmail.Example, Display.Setting("EMAIL"), Keyboard.Email); // задает клавиатуру для ввода адреса
    private readonly Button connect = Button("Подключиться");
    private readonly Button start = Button("Начать партию");
    private readonly Label status = new() { IsVisible = false };
    private readonly Label profile = new(); // строка никнейм + почта
    private readonly Label players = new(); 
    private readonly Label prompt = Heading("", 18);
    private readonly Label details = new();
    private readonly Label eventText = new(); // событие какое произошло
    private readonly VerticalStackLayout actions = new() { Spacing = 4 };
    private readonly VerticalStackLayout login;
    private readonly VerticalStackLayout game;
    private readonly Queue<GameEvent> effects = new(); // очередь игровых событий
    private RoomView? renderedState;
    private bool animating; // true - очередь уже обрабатывается

    public GamePage()
    {
        session = new Session(action => Dispatcher.Dispatch(action));
        session.Changed += Render;
        session.Animated += OnGameEvent;
        connect.Clicked += async (_, _) => await ConnectAsync(); // кнопка получает обработчик
        start.Clicked += async (_, _) => await session.StartAsync();
        var exit = Button("Выйти");
        exit.Clicked += async (_, _) => await session.DisconnectAsync(true);

        login = new VerticalStackLayout
        {
            Spacing = 4,
            Children = { Field(nick), Field(email, "Почта"), connect }// кнопка подключиться
        };
        var roster = new VerticalStackLayout { Spacing = 4, Children = { Heading("Игроки", 16), players } };
        var controls = new HorizontalStackLayout { Spacing = 8, Children = { start, exit } };
        game = new VerticalStackLayout
        {
            Spacing = 10,
            Children = { profile, roster, prompt, details, eventText, actions, controls }
        };
        var rules = Button("Правила");
        rules.Clicked += async (_, _) => await ShowRulesAsync();
        var header = new HorizontalStackLayout
        {
            Spacing = 12,
            Children = { Heading(Display.Title, 24), rules }
        };
        Content = new ScrollView // чтобы смогли прокрутить
        {
            Content = new VerticalStackLayout
            {
                Padding = 16,
                Spacing = 10,
                MaximumWidthRequest = 560,
                Children = { header, status, login, game }
            }
        };

        Render(); // форма входа
        Loaded += async (_, _) =>// событие загрузки страницы
        {
            if (Display.Setting("AUTO") == "1" && !session.Connected && !session.Busy)
                await ConnectAsync();
        };
    }

    private Task ConnectAsync() => session.ConnectAsync( 
        Display.Setting("HOST", LocalServerEndpoint.Host),
        Display.Setting("PORT", LocalServerEndpoint.Port.ToString()),
        Display.Setting("PIN"),
        nick.Text ?? "", email.Text ?? "");

    private async Task ShowRulesAsync()
    {
        const string gameRules = "Как играть в приложении";
        const string boardGameRules = "Правила настольной игры";
        const string boardGameCards = "Карты настольной игры";
        switch (await DisplayActionSheet("Правила", "Закрыть", null, gameRules, boardGameRules, boardGameCards))
        {
            case gameRules:
                await DisplayAlert(gameRules, Display.GameRules, "Закрыть");
                break;
            case boardGameRules:
                await DisplayAlert(boardGameRules, Display.Rules, "Закрыть");
                break;
            case boardGameCards:
                await ShowCardCatalogAsync();
                break;
        }
    }

    private Task ShowCardCatalogAsync() // каталог карт
    {
        var close = Button("Закрыть");
        close.Clicked += async (_, _) => await Navigation.PopModalAsync(); // возращаемся на игровой экран
        var content = new VerticalStackLayout
        {
            Padding = 16,
            Spacing = 12,
            MaximumWidthRequest = 560,
            Children = { Heading("Карты настольной игры", 24), close }
        };
        foreach (var card in Display.BoardGameCards) // карточки и опиание
        {
            content.Children.Add(new VerticalStackLayout
            {
                Spacing = 3,
                Children = { Heading(card.Name, 16), new Label { Text = card.Description } }
            });
        }
        return Navigation.PushModalAsync(new ContentPage { Content = new ScrollView { Content = content } });
    }

    private void Render()
    {
        status.Text = session.Status;
        status.IsVisible = status.Text.Length > 0; // статусик показываем
        login.IsVisible = !session.Connected; // видимость
        connect.IsEnabled = !session.Busy; // нажатие
        actions.IsEnabled = !session.Busy;
        start.IsEnabled = !session.Busy;
        game.IsVisible = session.Connected && session.State is not null;
        if (session.State == renderedState)
            return;

        renderedState = session.State;
        if (renderedState is not { } state)
        {
            effects.Clear();
            return;
        }

        profile.Text = session.Profile;
        players.Text = string.Join("\n", state.Players.Select((player, index) =>
            Display.RosterLine(player, index + 1, session.PlayerId)));
        prompt.Text = state.Prompt; // ващ ход
        start.IsVisible = state.CanStart;
        start.Text = state.Phase == RoomPhase.Finished ? "Сыграть ещё" : "Начать партию"; //выбор

        details.IsVisible = state.Phase == RoomPhase.Playing; // только во время партии показываем
        if (details.IsVisible)
        {
            var hand = string.Join("\n", state.Hand.Select(card => $"{card.Name} ×{card.Count} — {card.Description}"));
            if (hand.Length == 0)
                hand = "пусто";
            var lives = state.Players.First(player => player.Id == session.PlayerId).Lives;
            details.Text = $"Карт в колоде {state.Deck} · Жизни {lives}/3 · Свечи {state.Candles}/4";
            details.Text += $"\nКарты на руке\n{hand}";
            if (state.PrivateInfo is { } scan)
                details.Text += "\n" + scan;
        }

        actions.Children.Clear();
        for (var i = 0; i < state.Actions.Length; i++)
        {
            var index = i;
            var button = Button(state.Actions[i].Label);
            button.Clicked += async (_, _) => await session.ActAsync(state.Revision, index);
            actions.Children.Add(button);
        }
        actions.IsVisible = state.Actions.Length > 0;

        if (!animating)
            ShowLatestEvent();
    }

    private void ShowLatestEvent()
    {
        var current = session.State;
        var latest = current?.Events.LastOrDefault(entry =>
            entry.Effect is Effect.Draw or Effect.Hazard or Effect.Recovery or Effect.Echo or Effect.Play);
        eventText.Text = latest?.Text ?? "";
        eventText.IsVisible = current?.Phase != RoomPhase.Lobby && latest is not null;
    }

    private void OnGameEvent(GameEvent entry)
    {
        if (entry.Effect == Effect.Victory)
            return;

        effects.Enqueue(entry);
        _ = AnimateAsync();
    }

    private async Task AnimateAsync()
    {
        if (animating)
            return;

        animating = true;
        try
        {
            while (effects.TryDequeue(out var entry))
            {
                if (session.State?.Events.Any(item => item == entry) != true)
                    continue;

                eventText.Text = entry.Text;
                eventText.IsVisible = true;
                if (entry.Effect == Effect.Draw)
                {
                    eventText.TranslationY = 10;
                    await eventText.TranslateTo(0, 0, 240, Easing.CubicOut);
                }
                else if (entry.Effect == Effect.Hazard)
                {
                    foreach (var offset in new[] { 8, -6, 4, 0 })
                        await eventText.TranslateTo(offset, 0, 70);
                }
            }
        }
        finally
        {
            animating = false;
            eventText.TranslationY = 0;
            eventText.TranslationX = 0;
            ShowLatestEvent();
        }
    }

    private static Label Heading(string text, int fontSize) => new()
    {
        Text = text, FontSize = fontSize, FontAttributes = FontAttributes.Bold
    };

    private static Entry Input(string label, string value, Keyboard? keyboard = null) => new()
    {
        Placeholder = label, Text = value, Keyboard = keyboard ?? Keyboard.Text
    };

    private static VerticalStackLayout Field(Entry entry, string? label = null)
    {
        label ??= entry.Placeholder;
        SemanticProperties.SetDescription(entry, label);
        return new VerticalStackLayout { Children = { new Label { Text = label }, entry } };
    }

    private static Button Button(string text) => new()
    {
        Text = text, HorizontalOptions = LayoutOptions.Start, MinimumHeightRequest = 40
    };
}
