using System;

namespace TeklaDrawer
{
    /// <summary>
    /// Projects model / work-plane points into a drawing view's display coordinate system.
    /// Tekla drawing objects (dimensions, marks, section cuts) use these view-local millimetres.
    /// </summary>
    public static class ViewCoordinateTransform
    {
        public static XY ToView(
            double modelX,
            double modelY,
            double modelZ,
            double[] origin,
            double[] axisX,
            double[] axisY)
        {
            if (origin == null) throw new ArgumentNullException("origin");
            if (axisX == null) throw new ArgumentNullException("axisX");
            if (axisY == null) throw new ArgumentNullException("axisY");

            double dx = modelX - origin[0];
            double dy = modelY - origin[1];
            double dz = modelZ - origin[2];
            return new XY(
                dx * axisX[0] + dy * axisX[1] + dz * axisX[2],
                dx * axisY[0] + dy * axisY[1] + dz * axisY[2]);
        }

        public static XY ToView(double[] modelPoint, double[] origin, double[] axisX, double[] axisY)
        {
            if (modelPoint == null) throw new ArgumentNullException("modelPoint");
            double z = modelPoint.Length > 2 ? modelPoint[2] : 0;
            return ToView(modelPoint[0], modelPoint.Length > 1 ? modelPoint[1] : 0, z, origin, axisX, axisY);
        }

        /// <summary>
        /// Detects the live-test failure mode: treating global model X/Y as view coordinates.
        /// </summary>
        public static bool LooksLikeUntransformedModelXy(XY viewPoint, double modelX, double modelY, double toleranceMm)
        {
            double tol = toleranceMm > 0 ? toleranceMm : 1.0;
            return Math.Abs(viewPoint.X - modelX) <= tol && Math.Abs(viewPoint.Y - modelY) <= tol;
        }
    }
}
