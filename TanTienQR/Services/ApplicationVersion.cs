using System.Reflection;

namespace TanTienQR.Services;

/// <summary>
/// Single source for the user-visible version of the running application.
/// </summary>
public static class ApplicationVersion
{
    public const string Unknown = "0.0.0";

    public static string Current => GetDisplayVersion(typeof(ApplicationVersion).Assembly);

    public static string GetDisplayVersion(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        var informationalVersion = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informationalVersion))
        {
            var numericVersion = informationalVersion.Split('+', 2)[0].Split('-', 2)[0];
            if (Version.TryParse(numericVersion, out var parsed))
                return Format(parsed);
        }

        return Format(assembly.GetName().Version);
    }

    public static string Format(Version? version) => version is null
        ? Unknown
        : $"{version.Major}.{version.Minor}.{(version.Build < 0 ? 0 : version.Build)}";
}
