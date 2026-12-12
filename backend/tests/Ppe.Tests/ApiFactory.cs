using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace Ppe.Tests;

public sealed class ApiFactory(IDictionary<string, string?>? overrides = null) : WebApplicationFactory<Program>
{
    public const string JwtKey = "test-jwt-key-0123456789abcdef0123456789abcdef";
    public const string InternalToken = "test-internal-token-0123456789abcdef0123456789";
    public const string PublishUser = "pub";
    public const string PublishPassword = "pub-secret";
    public const string ReadUser = "reader";
    public const string ReadPassword = "reader-secret";
    public const string ApiUser = "api";
    public const string ApiPassword = "api-secret";

    private readonly string _db = Path.Combine(Path.GetTempPath(), $"ppe-test-{Guid.NewGuid():N}.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, config) =>
        {
            var settings = new Dictionary<string, string?>
            {
                ["Database:Provider"] = "Sqlite",
                ["Database:MigrateOnStartup"] = "false",
                ["ConnectionStrings:Sqlite"] = $"Data Source={_db}",
                ["Nats:Enabled"] = "false",
                ["Jwt:Key"] = JwtKey,
                ["Jwt:Issuer"] = "ppe",
                ["Jwt:Audience"] = "ppe",
                ["Internal:Token"] = InternalToken,
                ["Cors:Origins"] = "http://localhost:4200",
                ["MediaMtx:WebrtcPublicBase"] = "http://127.0.0.1:8889",
                ["MediaMtx:ApiBase"] = "",
                ["MediaMtx:PublishUser"] = PublishUser,
                ["MediaMtx:PublishPassword"] = PublishPassword,
                ["MediaMtx:ReadUser"] = ReadUser,
                ["MediaMtx:ReadPassword"] = ReadPassword,
                ["MediaMtx:ApiUser"] = ApiUser,
                ["MediaMtx:ApiPassword"] = ApiPassword
            };
            foreach (var (key, value) in overrides ?? new Dictionary<string, string?>())
                settings[key] = value;
            config.AddInMemoryCollection(settings);
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        try { File.Delete(_db); } catch { /* ignore */ }
    }
}
