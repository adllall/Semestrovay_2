namespace Kotiki.Protocol;

public static class LocalServerEndpoint
{
    public const string Host = "127.0.0.1";
    public const int Port = 7331;

    public static string GetPinPath(int port)
    {
        var localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!Path.IsPathFullyQualified(localData))
            throw new IOException("Не удалось определить папку локальных настроек.");
        return Path.Combine(localData, "Kotiki", "connections", $"tcp-{port}.sha256");
    }
}
