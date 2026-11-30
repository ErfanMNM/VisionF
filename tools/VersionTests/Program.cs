using System.Reflection;
using System.Runtime.CompilerServices;
using TanTienQR.Services;

if (args.Length != 1)
    throw new ArgumentException("Pass the expected build version, such as 1.0.0.");

var expectedVersion = args[0];
var appAssembly = typeof(ApplicationVersion).Assembly;
var informationalVersion = appAssembly
    .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
    ?? throw new InvalidOperationException("TanTienQR has no informational version metadata.");
var metadataVersion = informationalVersion.Split('+', 2)[0].Split('-', 2)[0];

var checks = new List<(string Name, bool Passed)>
{
    ("three-part version metadata matches the selected build version", metadataVersion == expectedVersion),
    ("assembly version metadata matches the selected build version",
        ApplicationVersion.Format(appAssembly.GetName().Version) == expectedVersion),
    ("shared helper reads and formats the app assembly metadata", ApplicationVersion.Current == expectedVersion),
    ("four-part assembly versions display as three numbers",
        ApplicationVersion.Format(new Version(4, 5, 6, 7)) == "4.5.6"),
    ("three-part assembly versions retain their build number",
        ApplicationVersion.Format(new Version(4, 5, 6)) == "4.5.6"),
    ("two-part assembly versions receive a zero build number",
        ApplicationVersion.Format(new Version(4, 5)) == "4.5.0"),
    ("missing version metadata has a stable fallback",
        ApplicationVersion.Format(null) == ApplicationVersion.Unknown),
    ("MainViewModel uses the shared version",
        InvokePrivateVersionBuilder(appAssembly, "TanTienQR.ViewModels.MainViewModel") == expectedVersion),
    ("DevViewModel uses the shared version",
        InvokePrivateVersionBuilder(appAssembly, "TanTienQR.ViewModels.DevViewModel") == expectedVersion),
    ("UpdateClient uses the shared version", ReadUpdateClientVersion() == expectedVersion),
};

foreach (var (name, passed) in checks)
    Console.WriteLine($"[{(passed ? "OK" : "FAIL")}] {name}");

Console.WriteLine($"App assembly metadata: AssemblyVersion={appAssembly.GetName().Version}; InformationalVersion={informationalVersion}");
Console.WriteLine($"Result: {checks.Count(c => c.Passed)}/{checks.Count} passed for {expectedVersion}");
return checks.All(c => c.Passed) ? 0 : 1;

static string? InvokePrivateVersionBuilder(Assembly assembly, string typeName)
{
    var viewModelType = assembly.GetType(typeName)
        ?? throw new TypeLoadException($"{typeName} was not found in the app assembly.");
    var method = viewModelType.GetMethod("BuildAppVersion", BindingFlags.NonPublic | BindingFlags.Static)
        ?? throw new MissingMethodException(viewModelType.FullName, "BuildAppVersion");
    return method.Invoke(null, null) as string;
}

static string? ReadUpdateClientVersion()
{
    var updateClientType = typeof(ApplicationVersion).Assembly.GetType("TanTienQR.Services.UpdateClient")
        ?? throw new TypeLoadException("UpdateClient was not found in the app assembly.");
    var client = RuntimeHelpers.GetUninitializedObject(updateClientType);
    var property = updateClientType.GetProperty("CurrentVersion")
        ?? throw new MissingMemberException(updateClientType.FullName, "CurrentVersion");
    return property.GetValue(client) as string;
}
