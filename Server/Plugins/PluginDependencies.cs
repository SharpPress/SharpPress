using System.Reflection;
using SharpPress.Plugins;

namespace SharpPress.Services
{
    public sealed record PluginRequirement(string Name, string? MinVersion, bool Optional)
    {
        public string Describe() => MinVersion == null ? Name : $"{Name} {MinVersion}+";
    }

    public sealed record UnmetRequirement(PluginRequirement Requirement, string? InstalledVersion);

    public static class PluginDependencies
    {
        public static IReadOnlyList<PluginRequirement> Read(Assembly assembly)
            => assembly.GetCustomAttributes<PluginDependencyAttribute>()
                .Where(attribute => !string.IsNullOrWhiteSpace(attribute.Name))
                .Select(attribute => new PluginRequirement(attribute.Name.Trim(), string.IsNullOrWhiteSpace(attribute.MinVersion) ? null : attribute.MinVersion.Trim(), attribute.Optional))
                .GroupBy(requirement => requirement.Name, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.OrderBy(requirement => requirement.Optional).First())
                .ToList();

        public static IReadOnlyList<PluginRequirement> FromMap(IReadOnlyDictionary<string, string>? hard, IReadOnlyDictionary<string, string>? soft)
        {
            var result = new List<PluginRequirement>();
            foreach (var (name, version) in hard ?? new Dictionary<string, string>())
                result.Add(new PluginRequirement(name, string.IsNullOrWhiteSpace(version) || version == "*" ? null : version, false));
            foreach (var (name, version) in soft ?? new Dictionary<string, string>())
            {
                if (!result.Any(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)))
                    result.Add(new PluginRequirement(name, string.IsNullOrWhiteSpace(version) || version == "*" ? null : version, true));
            }

            return result;
        }

        public static bool Satisfies(string? installed, string? minimum)
        {
            if (installed == null)
                return false;
            if (minimum == null)
                return true;
            if (!System.Version.TryParse(Normalize(minimum), out var needed))
                return true;
            return System.Version.TryParse(Normalize(installed), out var actual) && actual >= needed;
        }

        private static string Normalize(string version)
        {
            var core = version.Trim().TrimStart('v', 'V', '>', '=', ' ');
            var dash = core.IndexOfAny(new[] { '-', '+' });
            if (dash > 0)
                core = core[..dash];
            return core.Contains('.') ? core : core + ".0";
        }

        public static IReadOnlyList<UnmetRequirement> Unmet(IEnumerable<PluginRequirement> requirements, Func<string, string?> runningVersion)
            => requirements
                .Where(requirement => !requirement.Optional)
                .Select(requirement => (requirement, installed: runningVersion(requirement.Name)))
                .Where(pair => !Satisfies(pair.installed, pair.requirement.MinVersion))
                .Select(pair => new UnmetRequirement(pair.requirement, pair.installed))
                .ToList();

        public static bool StillWaiting<T>(IReadOnlyDictionary<string, T> current, string name, T record, bool enabled, bool running, int waitingFor) where T : class
            => current.TryGetValue(name, out var now) && ReferenceEquals(now, record) && enabled && !running && waitingFor > 0;

        public static IReadOnlyList<string> Dependents(string pluginName, IEnumerable<(string Name, IReadOnlyList<PluginRequirement> Requirements, IReadOnlyCollection<string> BoundTo)> plugins, bool includeOptional)
        {
            var result = new List<string>();
            var queue = new Queue<string>(new[] { pluginName });
            var all = plugins.ToList();
            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                foreach (var plugin in all)
                {
                    if (result.Contains(plugin.Name, StringComparer.OrdinalIgnoreCase) || string.Equals(plugin.Name, pluginName, StringComparison.OrdinalIgnoreCase))
                        continue;

                    var depends = plugin.Requirements.Any(requirement => string.Equals(requirement.Name, current, StringComparison.OrdinalIgnoreCase) && (includeOptional || !requirement.Optional))
                        || plugin.BoundTo.Contains(current, StringComparer.OrdinalIgnoreCase);
                    if (!depends)
                        continue;

                    result.Add(plugin.Name);
                    queue.Enqueue(plugin.Name);
                }
            }

            return result;
        }

        public static IReadOnlyList<IReadOnlyList<string>> Cycles(IEnumerable<(string Name, IReadOnlyList<PluginRequirement> Requirements)> plugins)
        {
            var graph = plugins.ToDictionary(plugin => plugin.Name, plugin => plugin.Requirements.Where(requirement => !requirement.Optional).Select(requirement => requirement.Name).ToList(), StringComparer.OrdinalIgnoreCase);
            var cycles = new List<IReadOnlyList<string>>();
            var state = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var stack = new List<string>();

            void Visit(string node)
            {
                state[node] = 1;
                stack.Add(node);
                foreach (var next in graph.TryGetValue(node, out var edges) ? edges : new List<string>())
                {
                    if (!graph.ContainsKey(next))
                        continue;
                    if (state.TryGetValue(next, out var mark) && mark == 1)
                    {
                        var start = stack.FindIndex(item => string.Equals(item, next, StringComparison.OrdinalIgnoreCase));
                        cycles.Add(stack.Skip(start).ToList());
                    }
                    else if (!state.ContainsKey(next))
                    {
                        Visit(next);
                    }
                }

                stack.RemoveAt(stack.Count - 1);
                state[node] = 2;
            }

            foreach (var node in graph.Keys)
            {
                if (!state.ContainsKey(node))
                    Visit(node);
            }

            return cycles;
        }
    }
}
