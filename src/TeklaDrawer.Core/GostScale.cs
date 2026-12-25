using System;
using System.Collections.Generic;
using System.Globalization;

namespace TeklaDrawer
{
    /// <summary>
    /// ГОСТ 2.302 series used for КМД drawings.
    /// </summary>
    public static class GostScale
    {
        public static readonly double[] ReductionDenominators =
        {
            1, 2, 2.5, 4, 5, 10, 15, 20, 25, 40, 50, 75, 100, 200, 400, 500, 800, 1000
        };

        public static readonly double[] BeamPreferredDenominators =
        {
            5, 10, 15, 20, 25, 40, 50, 75, 100
        };

        public static bool IsStandardDenominator(double denominator)
        {
            for (int i = 0; i < ReductionDenominators.Length; i++)
            {
                if (NearlyEqual(ReductionDenominators[i], denominator))
                    return true;
            }
            return false;
        }

        public static ScaleChoice FromDenominator(double denominator)
        {
            if (!IsStandardDenominator(denominator))
                throw new ArgumentOutOfRangeException("denominator", "Scale must belong to the GOST 2.302 series.");

            return new ScaleChoice
            {
                Numerator = 1,
                Denominator = denominator,
                Label = Format(denominator)
            };
        }

        public static string Format(double denominator)
        {
            if (NearlyEqual(denominator, Math.Round(denominator)))
                return "1:" + ((int)Math.Round(denominator)).ToString(CultureInfo.InvariantCulture);
            return "1:" + denominator.ToString("0.#", CultureInfo.InvariantCulture);
        }

        public static double PaperSize(double modelMm, double denominator)
        {
            if (denominator <= 0) throw new ArgumentOutOfRangeException("denominator");
            return modelMm / denominator;
        }

        public static ScaleChoice SelectLargestFitting(
            double modelWidthMm,
            double modelHeightMm,
            SheetFormat sheet,
            IList<double> allowedDenominators)
        {
            if (sheet == null) throw new ArgumentNullException("sheet");

            var series = NormalizeSeries(allowedDenominators);
            ScaleChoice fallback = FromDenominator(series[series.Count - 1]);

            for (int i = 0; i < series.Count; i++)
            {
                var candidate = FromDenominator(series[i]);
                if (SheetFit.Fits(modelWidthMm, modelHeightMm, candidate, sheet))
                    return candidate;
            }

            return fallback;
        }

        public static bool AnyFits(
            double modelWidthMm,
            double modelHeightMm,
            SheetFormat sheet,
            IList<double> allowedDenominators)
        {
            var series = NormalizeSeries(allowedDenominators);
            for (int i = 0; i < series.Count; i++)
            {
                if (SheetFit.Fits(modelWidthMm, modelHeightMm, FromDenominator(series[i]), sheet))
                    return true;
            }
            return false;
        }

        private static List<double> NormalizeSeries(IList<double> allowedDenominators)
        {
            var series = new List<double>();
            if (allowedDenominators == null || allowedDenominators.Count == 0)
            {
                series.AddRange(BeamPreferredDenominators);
            }
            else
            {
                foreach (var d in allowedDenominators)
                {
                    if (IsStandardDenominator(d) && !Contains(series, d))
                        series.Add(d);
                }
            }

            if (series.Count == 0)
                series.AddRange(BeamPreferredDenominators);

            series.Sort();
            return series;
        }

        private static bool Contains(List<double> series, double value)
        {
            for (int i = 0; i < series.Count; i++)
            {
                if (NearlyEqual(series[i], value))
                    return true;
            }
            return false;
        }

        internal static bool NearlyEqual(double a, double b)
        {
            return Math.Abs(a - b) < 1e-9;
        }
    }
}
