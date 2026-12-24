using System.Collections.Generic;
using FoundationDesigner.Core.Models;
using FoundationDesigner.Core.Selection;
using FoundationDesigner.Core.Clustering;
using Xunit;

namespace FoundationDesigner.Tests
{
    public class SelectionEngineTests
    {
        [Fact]
        public void Clusterer_ShouldGroupOverlappingColumns()
        {
            var clusterer = new ColumnClusterer();
            
            // Create 3 columns. Col 1 & 2 are close (intersect). Col 3 is far.
            var col1 = new Column { Node = "C1", X = 0, Y = 0 };
            col1.Reactions.Add(new Reaction { LoadCombination = "DL+LL", CombinationType = LoadCombinationType.Service, Fz = 1000 }); // requires ~4m2 -> 2x2m -> radius 1m

            var col2 = new Column { Node = "C2", X = 1.5, Y = 0 }; // 1.5m away. 1m + 1m > 1.5m -> overlap
            col2.Reactions.Add(new Reaction { LoadCombination = "DL+LL", CombinationType = LoadCombinationType.Service, Fz = 1000 });

            var col3 = new Column { Node = "C3", X = 10, Y = 10 }; // far away
            col3.Reactions.Add(new Reaction { LoadCombination = "DL+LL", CombinationType = LoadCombinationType.Service, Fz = 1000 });

            var columns = new List<Column> { col1, col2, col3 };
            double sbc = 250; // kN/m2

            var clusters = clusterer.ClusterColumns(columns, sbc);

            Assert.Equal(2, clusters.Count);
            
            // One cluster should have 2 columns, the other 1
            var largeCluster = clusters.Find(c => c.Count == 2);
            var smallCluster = clusters.Find(c => c.Count == 1);

            Assert.NotNull(largeCluster);
            Assert.NotNull(smallCluster);
            Assert.Contains(col1, largeCluster);
            Assert.Contains(col2, largeCluster);
            Assert.Contains(col3, smallCluster);
        }

        [Fact]
        public void SelectionEngine_ShouldSelectCombinedForCloseColumns()
        {
            var engine = new FoundationSelectionEngine();
            
            var col1 = new Column { Node = "C1", X = 0, Y = 0 };
            col1.Reactions.Add(new Reaction { LoadCombination = "DL+LL", CombinationType = LoadCombinationType.Service, Fz = 1000 });

            var col2 = new Column { Node = "C2", X = 1.5, Y = 0 };
            col2.Reactions.Add(new Reaction { LoadCombination = "DL+LL", CombinationType = LoadCombinationType.Service, Fz = 1000 });

            var decision = engine.SelectFoundationSystem(new List<Column> { col1, col2 });

            Assert.Equal(FoundationType.CombinedRectangular, decision.SelectedType);
        }

        [Fact]
        public void SelectionEngine_ShouldSelectStrapForFarColumns()
        {
            var engine = new FoundationSelectionEngine();
            
            var col1 = new Column { Node = "C1", X = 0, Y = 0 };
            col1.Reactions.Add(new Reaction { LoadCombination = "DL+LL", CombinationType = LoadCombinationType.Service, Fz = 1000 });

            var col2 = new Column { Node = "C2", X = 4.0, Y = 0 }; // Distance > 3.0m
            col2.Reactions.Add(new Reaction { LoadCombination = "DL+LL", CombinationType = LoadCombinationType.Service, Fz = 1000 });

            var decision = engine.SelectFoundationSystem(new List<Column> { col1, col2 });

            Assert.Equal(FoundationType.Strap, decision.SelectedType);
        }
    }
}
