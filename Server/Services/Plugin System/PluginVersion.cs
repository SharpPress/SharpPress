using System.Reflection;

namespace SharpPress.Plugins
{
    public static class PluginVersion
    {
        public const string Unset = "1.0.0";

        public static string? OfAssembly(Assembly assembly)
        {
            var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(informational))
                return informational.Split('+')[0].Trim();

            var version = assembly.GetName().Version;
            return version == null ? null : $"{version.Major}.{version.Minor}.{Math.Max(0, version.Build)}";
        }

        public static string Pick(string? fromAssembly, string? declared, Action<string>? warn = null)
        {
            declared = declared?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(fromAssembly) || (fromAssembly == Unset && declared.Length > 0))
                return declared;

            if (declared.Length > 0 && !string.Equals(declared, fromAssembly, StringComparison.OrdinalIgnoreCase))
                warn?.Invoke($"declares version {declared} but its assembly is {fromAssembly}; using {fromAssembly}.");

            return fromAssembly;
        }
    }
}
