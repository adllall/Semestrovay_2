using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Kotiki.Server;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls($"http://127.0.0.1:{builder.Configuration.GetValue("http-port", 7330)}");
builder.Services.AddSingleton<Room>();
builder.Services.AddSingleton(_ => CreateCertificate());
builder.Services.AddHostedService<SocketServer>();
var app = builder.Build();
app.MapGet("/", () => Results.Text("Зомби котята. Состояние комнаты доступно по /api/status."));
app.MapGet("/api/status", (Room room) => Results.Ok(room.Status()));
await app.RunAsync();

static X509Certificate2 CreateCertificate()
{
    using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    var request = new CertificateRequest("CN=Kotiki Classroom Server", key, HashAlgorithmName.SHA256);
    var names = new SubjectAlternativeNameBuilder();
    names.AddDnsName("localhost");
    names.AddIpAddress(IPAddress.Loopback);
    request.CertificateExtensions.Add(names.Build());
    request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
    request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
    using var generated = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(7));
    // Schannel needs a private-key handle backed by the Windows user key store.
    var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
    var pfx = generated.Export(X509ContentType.Pkcs12, password);
    try { return X509CertificateLoader.LoadPkcs12(pfx, password, X509KeyStorageFlags.UserKeySet); }
    finally { CryptographicOperations.ZeroMemory(pfx); }
}
