using System.Collections.Generic;

namespace FoundationDesigner.Core.Models
{
    public class Column
    {
        public string Node { get; set; } = string.Empty;
        public double X { get; set; }
        public double Y { get; set; }
        public double LengthX { get; set; }
        public double WidthY { get; set; }

        public List<Reaction> Reactions { get; set; } = new List<Reaction>();
    }
}
