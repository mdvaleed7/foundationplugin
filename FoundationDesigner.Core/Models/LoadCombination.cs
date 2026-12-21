namespace FoundationDesigner.Core.Models
{
    public enum LoadCombinationType
    {
        Service,
        Ultimate,
        Unknown
    }

    public class LoadCombination
    {
        public string Name { get; set; }
        public LoadCombinationType Type { get; set; }

        public LoadCombination(string name)
        {
            Name = name;
            Type = ClassifyCombination(name);
        }

        private LoadCombinationType ClassifyCombination(string name)
        {
            var upper = name.ToUpper();
            // A simple heuristic for IS 456:
            // If it contains 1.5, 1.2, 0.9 it's likely Ultimate.
            // If it's just DL+LL or similar without load factors > 1.0, it's Service.
            if (upper.Contains("1.5") || upper.Contains("1.2") || upper.Contains("0.9"))
            {
                return LoadCombinationType.Ultimate;
            }
            if (upper.Contains("DL") || upper.Contains("LL") || upper.Contains("EQ") || upper.Contains("WL"))
            {
                return LoadCombinationType.Service;
            }
            return LoadCombinationType.Unknown;
        }
    }
}
