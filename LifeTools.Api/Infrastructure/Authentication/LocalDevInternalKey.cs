using System.Security.Cryptography;
using System.Text;

namespace LifeTools.Api.Infrastructure.Authentication;

internal sealed class LocalDevInternalKey(string? value)
{
    public const string Header = "X-Local-Dev-Internal-Key";
    public string? Value { get; } = string.IsNullOrWhiteSpace(value) ? null : value;

    public static LocalDevInternalKey Load(IHostEnvironment environment)
    {
        if (!environment.IsDevelopment())
            return new(null);

        // Do not enable the bypass through appsettings, command-line or environment overrides.
        using var secrets = new ConfigurationManager();
        secrets.AddUserSecrets<Program>(optional: true, reloadOnChange: false);
        return new(secrets["LocalDevInternalKey"]);
    }

    public bool Matches(IHeaderDictionary headers) =>
        Value is not null && headers[Header] is { Count: 1 } values && values[0] is { } supplied &&
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Value), Encoding.UTF8.GetBytes(supplied));
}
