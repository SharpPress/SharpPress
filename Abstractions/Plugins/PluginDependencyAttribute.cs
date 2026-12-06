namespace SharpPress.Plugins
{
    [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
    public sealed class PluginDependencyAttribute : Attribute
    {
        public PluginDependencyAttribute(string name)
        {
            Name = name;
        }

        public string Name { get; }

        public string? MinVersion { get; set; }

        public bool Optional { get; set; }
    }
}
