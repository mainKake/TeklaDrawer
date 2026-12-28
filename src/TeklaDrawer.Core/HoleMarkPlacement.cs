using System;

namespace TeklaDrawer
{
    /// <summary>
    /// Places hole-mark text next to the hole in view-local millimetres.
    /// Insertion stays inside a neighbourhood of the view bounds so leaders cannot
    /// shoot to untransformed model coordinates.
    /// </summary>
    public static class HoleMarkPlacement
    {
        public const double DefaultOffsetMm = 40;
        public const double NeighbourhoodMm = 80;

        public static void Place(HoleMark mark, Bounds2 viewBounds, double offsetMm)
        {
            if (mark == null)
                return;

            double offset = offsetMm > 0 ? offsetMm : DefaultOffsetMm;
            XY hole = mark.Location;
            double textX = hole.X;
            double textY = hole.Y + offset;

            if (viewBounds.Valid)
            {
                if (hole.Y >= viewBounds.CenterY)
                    textY = hole.Y + offset;
                else
                    textY = hole.Y - offset;

                textX = Clamp(textX, viewBounds.Left - NeighbourhoodMm, viewBounds.Right + NeighbourhoodMm);
                textY = Clamp(textY, viewBounds.Bottom - NeighbourhoodMm, viewBounds.Top + NeighbourhoodMm);
            }

            mark.LeaderStart = hole;
            mark.Insertion = new XY(textX, textY);
        }

        public static bool IsInsideNeighbourhood(XY point, Bounds2 viewBounds, double neighbourhoodMm)
        {
            if (!point.IsValid)
                return false;
            if (!viewBounds.Valid)
                return true;

            double pad = neighbourhoodMm > 0 ? neighbourhoodMm : NeighbourhoodMm;
            return point.X >= viewBounds.Left - pad - 1e-6
                && point.X <= viewBounds.Right + pad + 1e-6
                && point.Y >= viewBounds.Bottom - pad - 1e-6
                && point.Y <= viewBounds.Top + pad + 1e-6;
        }

        private static double Clamp(double value, double min, double max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
