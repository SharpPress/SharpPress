using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Mvc.Razor.Compilation;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.RazorPages.Infrastructure;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.Caching.Memory;
using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;

namespace SharpPress.Services
{
    public sealed class RazorCacheCleaner
    {
        private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private const int MaxDepth = 5;

        private readonly IServiceProvider _serviceProvider;
        private readonly Logger _logger;

        public RazorCacheCleaner(IServiceProvider serviceProvider, Logger logger)
        {
            _serviceProvider = serviceProvider;
            _logger = logger;
        }

        private static readonly string[] StaticCachePrefixes =
        {
            "Microsoft.AspNetCore",
            "Microsoft.Extensions",
            "Microsoft.Net.Http",
            "System.Text.Json",
            "System.ComponentModel",
            "System.Linq.Expressions",
            "System.Diagnostics.DiagnosticSource",
            "Newtonsoft.Json",
            "MySqlConnector",
            "SharpPress"
        };

        public void Purge(params Assembly[] assemblies)
        {
            if (assemblies.Length == 0) return;

            var stopped = new HashSet<Assembly>(assemblies);
            var visited = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
            foreach (var assembly in stopped)
                Guard("type descriptors", () => System.ComponentModel.TypeDescriptor.Refresh(assembly));
            Guard("update handlers", () => RunUpdateHandlers(stopped));
            Guard("static caches", () => PurgeStatics(stopped, visited));
            Guard("Newtonsoft attribute caches", () => PurgeGenericStatics(stopped, visited));

            foreach (var root in Roots().Reverse())
                Guard(root.GetType().Name, () => PurgeGraph(root, stopped, visited, MaxDepth));
        }

        public bool ResetViews()
        {
            var compiler = _serviceProvider.GetService<IViewCompilerProvider>()?.GetCompiler();
            var engine = _serviceProvider.GetService<IRazorViewEngine>();
            var cleared = ClearCache(compiler) & ClearCache(engine);
            if (!cleared)
                _logger.LogWarning("Could not reset the Razor view list after a plugin change; restart the site if a plugin page can't find its views.");
            return cleared;
        }

        private bool ClearCache(object? target)
        {
            var clear = target?.GetType().GetMethod("ClearCache", AnyInstance, null, Type.EmptyTypes, null);
            if (clear == null)
                return false;

            try
            {
                clear.Invoke(target, null);
                return true;
            }
            catch (TargetInvocationException ex)
            {
                _logger.LogWarning($"Could not reset Razor caches ({target!.GetType().Name}): {ex.InnerException?.Message ?? ex.Message}");
                return false;
            }
        }

        private static readonly Type[] SerializationAttributes =
        {
            typeof(System.Runtime.Serialization.DataContractAttribute),
            typeof(System.Runtime.Serialization.DataMemberAttribute),
            typeof(NonSerializedAttribute),
            typeof(SerializableAttribute)
        };

        private static void PurgeGenericStatics(HashSet<Assembly> stopped, Dictionary<object, int> visited)
        {
            var newtonsoft = typeof(Newtonsoft.Json.JsonConvert).Assembly;
            var getter = newtonsoft.GetType("Newtonsoft.Json.Serialization.CachedAttributeGetter`1");
            if (getter == null)
                return;

            var attributeTypes = newtonsoft.GetTypes()
                .Where(type => typeof(Attribute).IsAssignableFrom(type))
                .Concat(SerializationAttributes)
                .Append(typeof(Attribute));

            foreach (var attributeType in attributeTypes)
            {
                Type closed;
                try
                {
                    closed = getter.MakeGenericType(attributeType);
                }
                catch (ArgumentException)
                {
                    continue;
                }

                foreach (var field in closed.GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
                {
                    object? value;
                    try { value = field.GetValue(null); }
                    catch (TargetInvocationException) { continue; }
                    catch (FieldAccessException) { continue; }

                    PurgeGraph(value, stopped, visited, MaxDepth);
                }
            }
        }

        private void Guard(string label, Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _logger.LogWarning($"Could not purge Razor caches ({label}): {ex.Message}");
            }
        }

        private void RunUpdateHandlers(HashSet<Assembly> stopped)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (stopped.Contains(assembly) || assembly.IsDynamic || assembly.IsCollectible) continue;

                IEnumerable<System.Reflection.Metadata.MetadataUpdateHandlerAttribute> attributes;
                try { attributes = assembly.GetCustomAttributes<System.Reflection.Metadata.MetadataUpdateHandlerAttribute>().ToList(); }
                catch { continue; }

                foreach (var attribute in attributes)
                {
                    try
                    {
                        var method = attribute.HandlerType.GetMethod(
                            "ClearCache",
                            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                            null,
                            new[] { typeof(Type[]) },
                            null);

                        method?.Invoke(null, new object?[] { null });
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning($"Cache handler {attribute.HandlerType.Name} failed: {ex.InnerException?.Message ?? ex.Message}");
                    }
                }
            }
        }

        private void PurgeStatics(HashSet<Assembly> stopped, Dictionary<object, int> visited)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (stopped.Contains(assembly) || assembly.IsDynamic || assembly.IsCollectible) continue;

                var name = assembly.GetName().Name;
                if (name == null || !StaticCachePrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal))) continue;

                Type[] types;
                try { types = assembly.GetTypes(); }
                catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t != null).ToArray()!; }
                catch { continue; }

                foreach (var type in types)
                {
                    if (type.ContainsGenericParameters) continue;

                    FieldInfo[] fields;
                    try { fields = type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly); }
                    catch { continue; }

                    foreach (var field in fields)
                    {
                        if (field.IsLiteral || field.FieldType.IsValueType || field.FieldType == typeof(string)) continue;

                        object? value;
                        try { value = field.GetValue(null); }
                        catch { continue; }

                        PurgeGraph(value, stopped, visited, MaxDepth);
                    }
                }
            }
        }

        private IEnumerable<object> Roots()
        {
            var types = new[]
            {
                typeof(IViewCompilerProvider),
                typeof(IRazorViewEngine),
                typeof(IRazorPageFactoryProvider),
                typeof(PageLoader),
                typeof(IPageActivatorProvider),
                typeof(IPageModelActivatorProvider),
                typeof(IPageFactoryProvider),
                typeof(IModelMetadataProvider),
                typeof(IObjectModelValidator),
                typeof(IActionInvokerFactory),
                typeof(IActionDescriptorCollectionProvider),
                typeof(IHtmlGenerator)
            };

            yield return _serviceProvider;

            foreach (var type in types)
            {
                object? service = null;
                try { service = _serviceProvider.GetService(type); }
                catch { service = null; }

                if (service != null) yield return service;
            }

            var provider = _serviceProvider.GetService<IViewCompilerProvider>();
            var compiler = provider?.GetCompiler();
            if (compiler != null) yield return compiler;
        }

        private static void PurgeGraph(object? node, HashSet<Assembly> stopped, Dictionary<object, int> visited, int depth)
        {
            if (node == null || depth < 0) return;

            var type = node.GetType();
            if (type.IsPrimitive || type.IsEnum || node is string || node is Type || node is Delegate) return;
            if (visited.TryGetValue(node, out var seenDepth) && seenDepth >= depth) return;
            visited[node] = depth;

            if (node is MemoryCache memoryCache)
            {
                memoryCache.Compact(1.0);
                return;
            }

            if (node is IDictionary dictionary)
            {
                PurgeDictionary(dictionary, stopped);

                var values = new List<object?>();
                try
                {
                    foreach (DictionaryEntry entry in dictionary)
                        values.Add(entry.Value);
                }
                catch (InvalidOperationException)
                {
                }

                foreach (var value in values)
                    PurgeGraph(value, stopped, visited, depth - 1);

                return;
            }

            if (node is Array array)
            {
                foreach (var item in array)
                    if (item != null && IsMvcType(item.GetType())) PurgeGraph(item, stopped, visited, depth - 1);
                return;
            }

            if (!IsMvcType(type))
                return;

            for (var current = type; current != null && current != typeof(object); current = current.BaseType)
            {
                foreach (var field in current.GetFields(AnyInstance | BindingFlags.DeclaredOnly))
                {
                    if (field.FieldType.IsPrimitive || field.FieldType.IsEnum || field.FieldType == typeof(string)) continue;

                    object? value;
                    try { value = field.GetValue(node); }
                    catch { continue; }

                    PurgeGraph(value, stopped, visited, depth - 1);
                }
            }
        }

        private static bool IsMvcType(Type type)
            => type.Namespace != null
                && (type.Namespace.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal)
                    || type.Namespace.StartsWith("Microsoft.Extensions", StringComparison.Ordinal)
                    || type.Namespace.StartsWith("System.Text.Json", StringComparison.Ordinal)
                    || type.Namespace.StartsWith("System.ComponentModel", StringComparison.Ordinal)
                    || type.Namespace.StartsWith("Newtonsoft.Json", StringComparison.Ordinal)
                    || type.Namespace.StartsWith("MySqlConnector", StringComparison.Ordinal)
                    || type.Namespace.StartsWith("SharpPress", StringComparison.Ordinal));

        private static void PurgeDictionary(IDictionary dictionary, HashSet<Assembly> stopped)
        {
            if (dictionary.IsFixedSize || dictionary.IsReadOnly) return;

            if (IsMetadataCache(dictionary.GetType()))
            {
                dictionary.Clear();
                return;
            }

            var stale = new List<object>();
            try
            {
                foreach (DictionaryEntry entry in dictionary)
                {
                    if (References(entry.Key, stopped, 3) || References(entry.Value, stopped, 3))
                        stale.Add(entry.Key);
                }
            }
            catch (InvalidOperationException)
            {
                return;
            }

            foreach (var key in stale)
                dictionary.Remove(key);
        }

        private static bool IsMetadataCache(Type type)
            => type.IsGenericType
                && type.GetGenericTypeDefinition() == typeof(ConcurrentDictionary<,>)
                && (type.GetGenericArguments()[0] == typeof(ModelMetadataIdentity) || type.GetGenericArguments()[0] == typeof(ModelMetadata));

        private static bool References(object? value, HashSet<Assembly> stopped, int depth)
        {
            if (value == null || depth < 0) return false;

            var type = value.GetType();
            if (type.IsPrimitive || type.IsEnum || value is string) return false;

            if (value is Type t) return TypeBelongs(t, stopped);
            if (value is MemberInfo member)
                return (member.DeclaringType != null && TypeBelongs(member.DeclaringType, stopped))
                    || (member is MethodInfo { IsGenericMethod: true } genericMethod && genericMethod.GetGenericArguments().Any(a => TypeBelongs(a, stopped)));

            if (value is ParameterInfo parameter)
                return TypeBelongs(parameter.ParameterType, stopped) || References(parameter.Member, stopped, depth - 1);

            if (value is Module module) return stopped.Contains(module.Assembly);
            if (value is Assembly assemblyValue) return stopped.Contains(assemblyValue);
            if (stopped.Contains(type.Assembly)) return true;

            if (value is Delegate del)
                return TypeBelongs(del.Method.DeclaringType, stopped) || References(del.Target, stopped, depth - 1);

            if (value is Task task)
            {
                if (!task.IsCompletedSuccessfully || !task.GetType().IsGenericType) return false;
                return References(task.GetType().GetProperty("Result")?.GetValue(task), stopped, depth - 1);
            }

            if (value is IEnumerable)
            {
                if (value is not ICollection collection)
                    return false;

                try
                {
                    foreach (var item in collection)
                        if (References(item, stopped, depth - 1)) return true;
                }
                catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
                {
                    return false;
                }

                return false;
            }

            if (type.Assembly == typeof(string).Assembly) return false;

            for (var current = type; current != null && current != typeof(object); current = current.BaseType)
            {
                foreach (var field in current.GetFields(AnyInstance | BindingFlags.DeclaredOnly))
                {
                    if (field.FieldType.IsPrimitive || field.FieldType.IsEnum || field.FieldType == typeof(string)) continue;

                    object? fieldValue;
                    try { fieldValue = field.GetValue(value); }
                    catch { continue; }

                    if (References(fieldValue, stopped, depth - 1)) return true;
                }
            }

            return false;
        }

        private static bool TypeBelongs(Type? type, HashSet<Assembly> stopped)
        {
            if (type == null) return false;
            if (stopped.Contains(type.Assembly)) return true;
            if (type.HasElementType) return TypeBelongs(type.GetElementType(), stopped);
            if (type.IsGenericType)
            {
                foreach (var argument in type.GetGenericArguments())
                    if (TypeBelongs(argument, stopped)) return true;
            }

            return false;
        }
    }
}
