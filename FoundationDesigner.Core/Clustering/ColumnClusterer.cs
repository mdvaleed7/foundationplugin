using System;
using System.Collections.Generic;
using System.Linq;
using FoundationDesigner.Core.Models;
using NetTopologySuite.Geometries;

namespace FoundationDesigner.Core.Clustering
{
    public class ColumnClusterer
    {
        private readonly GeometryFactory _geometryFactory = new GeometryFactory();

        public List<List<Column>> ClusterColumns(List<Column> columns, double sbc)
        {
            var clusters = new List<List<Column>>();
            var unvisited = new HashSet<Column>(columns);

            // Step 1: Create initial polygons based on max service axial load
            var columnPolygons = new Dictionary<Column, Polygon>();
            foreach (var col in columns)
            {
                if (col.Reactions.Any(r => !r.HasExplicitCombinationType) ||
                    !col.Reactions.Any(r => r.CombinationType == LoadCombinationType.Service && r.IsCompressive))
                    throw new ArgumentException("Clustering requires explicitly typed reactions and a compressive service case for each column.");
                var maxFz = col.Reactions
                    .Where(r => r.CombinationType == LoadCombinationType.Service)
                    .Where(r => r.IsCompressive)
                    .Max(r => (double?)r.Fz) ?? 0;

                // Required area approx with 10% self weight
                double requiredArea = maxFz * 1.1 / sbc;
                if (requiredArea < 1.0) requiredArea = 1.0; // Min 1m2

                double side = Math.Sqrt(requiredArea);
                double hw = side / 2.0;

                var coordinates = new Coordinate[]
                {
                    new Coordinate(col.X - hw, col.Y - hw),
                    new Coordinate(col.X + hw, col.Y - hw),
                    new Coordinate(col.X + hw, col.Y + hw),
                    new Coordinate(col.X - hw, col.Y + hw),
                    new Coordinate(col.X - hw, col.Y - hw) // Close the polygon
                };

                columnPolygons[col] = _geometryFactory.CreatePolygon(coordinates);
            }

            // Step 2: Spatial graph clustering (Connected Components)
            while (unvisited.Any())
            {
                var currentCluster = new List<Column>();
                var queue = new Queue<Column>();

                var startNode = unvisited.First();
                queue.Enqueue(startNode);
                unvisited.Remove(startNode);

                while (queue.Any())
                {
                    var current = queue.Dequeue();
                    currentCluster.Add(current);
                    var currentPoly = columnPolygons[current];

                    var neighbors = unvisited.Where(u => currentPoly.Intersects(columnPolygons[u])).ToList();
                    
                    foreach (var neighbor in neighbors)
                    {
                        unvisited.Remove(neighbor);
                        queue.Enqueue(neighbor);
                    }
                }

                clusters.Add(currentCluster);
            }

            return clusters;
        }
    }
}
