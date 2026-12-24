namespace FoundationDesigner.Core.Models
{
    public enum LoadCombinationType
    {
        Unknown,
        Service,
        Ultimate
    }

    public class LoadCombination
    {
        public LoadCombination(string name, LoadCombinationType type = LoadCombinationType.Unknown) =>
            (Name, Type) = (name, type);
        public string Name { get; set; }
        public LoadCombinationType Type { get; set; }
    }
}
