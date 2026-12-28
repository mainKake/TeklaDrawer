using System;
using System.Collections.Generic;

namespace TeklaDrawer
{
    /// <summary>
    /// Projects and orders dimension points along a view axis.
    /// Tekla 2020 StraightDimensionSet.points are not always stored in dimension-line order,
    /// and Euclidean steps on offset/sloped points differ from the displayed projected values.
    /// </summary>
    public static class DimensionGeometry
    {
        public static double Station(XY point, Axis axis)
        {
            return axis == Axis.X ? point.X : point.Y;
        }

        public static List<XY> OrderAlongAxis(IEnumerable<XY> points, Axis axis)
        {
            var list = new List<XY>();
            if (points == null)
                return list;

            foreach (var point in points)
            {
                if (point.IsValid)
                    list.Add(point);
            }

            list.Sort((a, b) =>
            {
                int cmp = Station(a, axis).CompareTo(Station(b, axis));
                if (cmp != 0)
                    return cmp;
                return axis == Axis.X ? a.Y.CompareTo(b.Y) : a.X.CompareTo(b.X);
            });
            return list;
        }

        public static List<double> ProjectedStations(IEnumerable<XY> points, Axis axis, double tolerance)
        {
            var stations = new List<double>();
            foreach (var point in OrderAlongAxis(points, axis))
                stations.Add(Station(point, axis));
            return UniqueSorted(stations, tolerance);
        }

        public static List<double> ProjectedSteps(IList<XY> points, Axis axis)
        {
            var ordered = OrderAlongAxis(points, axis);
            var steps = new List<double>();
            for (int i = 0; i < ordered.Count - 1; i++)
                steps.Add(Math.Abs(Station(ordered[i + 1], axis) - Station(ordered[i], axis)));
            return steps;
        }

        public static double EuclideanDistance(XY a, XY b)
        {
            double dx = a.X - b.X;
            double dy = a.Y - b.Y;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        public static List<XY> ChainPoints(Axis axis, IEnumerable<double> stations)
        {
            return ChainPoints(axis, stations, 0);
        }

        public static List<XY> ChainPoints(Axis axis, IEnumerable<double> stations, double face)
        {
            var points = new List<XY>();
            if (stations == null)
                return points;

            var ordered = new List<double>(stations);
            ordered.Sort();
            foreach (var station in ordered)
            {
                if (axis == Axis.X)
                    points.Add(new XY(station, face));
                else
                    points.Add(new XY(face, station));
            }
            return points;
        }

        public static double RoundMm(double value)
        {
            return Math.Round(value, MidpointRounding.AwayFromZero);
        }

        public static List<double> RoundStations(IEnumerable<double> stations)
        {
            var raw = new List<double>();
            if (stations == null)
                return raw;
            foreach (var station in stations)
                raw.Add(station);
            if (raw.Count == 0)
                return raw;

            raw.Sort();
            double rawMin = raw[0];
            double roundedMin = RoundMm(rawMin);
            var rounded = new List<double>();
            foreach (var station in raw)
            {
                double value = roundedMin + RoundMm(station - rawMin);
                if (rounded.Count == 0 || rounded[rounded.Count - 1] != value)
                    rounded.Add(value);
            }
            return rounded;
        }

        public static double ViewDistanceFromPaper(double paperMm, double scaleDenominator)
        {
            double scale = scaleDenominator > 0 ? scaleDenominator : 1.0;
            return Math.Abs(paperMm) * scale;
        }

        public static List<double> ClampStations(IEnumerable<double> stations, double left, double right, double tolerance)
        {
            var result = new List<double>();
            if (stations == null)
                return result;

            double min = Math.Min(left, right);
            double max = Math.Max(left, right);
            double tol = tolerance > 0 ? tolerance : 0;
            foreach (var station in stations)
            {
                if (station < min - tol || station > max + tol)
                    continue;
                double clamped = station;
                if (clamped < min) clamped = min;
                if (clamped > max) clamped = max;
                result.Add(clamped);
            }
            return UniqueSorted(result, tol);
        }

        public static bool SpanWithin(DimensionRow row, double maxSpan, double tolerance)
        {
            if (row == null || row.Points == null || row.Points.Count < 2)
                return false;
            double span = row.Axis == Axis.X
                ? Math.Abs(row.Points[row.Points.Count - 1].X - row.Points[0].X)
                : Math.Abs(row.Points[row.Points.Count - 1].Y - row.Points[0].Y);
            return span <= maxSpan + (tolerance > 0 ? tolerance : 0);
        }

        public static bool PointsNearBounds(DimensionRow row, Bounds2 bounds, double neighbourhoodMm)
        {
            if (row == null || row.Points == null || row.Points.Count == 0)
                return false;
            if (!bounds.Valid)
                return true;

            double pad = neighbourhoodMm > 0 ? neighbourhoodMm : 1.0;
            foreach (var point in row.Points)
            {
                if (!point.IsValid)
                    return false;
                if (point.X < bounds.Left - pad || point.X > bounds.Right + pad)
                    return false;
                if (point.Y < bounds.Bottom - pad || point.Y > bounds.Top + pad)
                    return false;
            }
            return true;
        }

        public static List<double> UniqueSorted(IEnumerable<double> values, double tolerance)
        {
            var sorted = new List<double>();
            if (values != null)
            {
                foreach (var value in values)
                    sorted.Add(value);
            }
            sorted.Sort();

            var unique = new List<double>();
            double tol = tolerance > 0 ? tolerance : 0;
            foreach (var value in sorted)
            {
                if (unique.Count == 0 || Math.Abs(unique[unique.Count - 1] - value) > tol)
                    unique.Add(value);
            }
            return unique;
        }
    }
}
