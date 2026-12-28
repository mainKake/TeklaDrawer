using System;
using System.Collections.Generic;

namespace TeklaDrawer
{
    public sealed class SheetFormat
    {
        public string Name;
        public double WidthMm;
        public double HeightMm;
        public double MarginLeftMm;
        public double MarginRightMm;
        public double MarginTopMm;
        public double MarginBottomMm;
        public double TitleBlockHeightMm;
        public double RightReserveMm;
        public double BottomReserveMm;

        public double UsableWidthMm
        {
            get { return WidthMm - MarginLeftMm - MarginRightMm - RightReserveMm; }
        }

        public double UsableHeightMm
        {
            get
            {
                double bottom = BottomReserveMm > TitleBlockHeightMm ? BottomReserveMm : TitleBlockHeightMm;
                return HeightMm - MarginTopMm - MarginBottomMm - bottom;
            }
        }

        public static readonly string[] SizeSeries = { "A4", "A3", "A2", "A1", "A0" };

        public static IList<string> FormatsFrom(string startName)
        {
            string start = string.IsNullOrWhiteSpace(startName) ? "A3" : startName.Trim().ToUpperInvariant();
            int index = 0;
            for (int i = 0; i < SizeSeries.Length; i++)
            {
                if (string.Equals(SizeSeries[i], start, StringComparison.OrdinalIgnoreCase))
                {
                    index = i;
                    break;
                }
            }

            var formats = new List<string>();
            for (int i = index; i < SizeSeries.Length; i++)
                formats.Add(SizeSeries[i]);
            return formats;
        }

        public static SheetFormat Parse(string name, bool landscape)
        {
            if (string.IsNullOrWhiteSpace(name))
                name = "A3";

            double shortSide;
            double longSide;
            switch (name.Trim().ToUpperInvariant())
            {
                case "A0": shortSide = 841; longSide = 1189; break;
                case "A1": shortSide = 594; longSide = 841; break;
                case "A2": shortSide = 420; longSide = 594; break;
                case "A4": shortSide = 210; longSide = 297; break;
                default: shortSide = 297; longSide = 420; name = "A3"; break;
            }

            var sheet = new SheetFormat();
            sheet.Name = name.Trim().ToUpperInvariant();
            sheet.WidthMm = landscape ? longSide : shortSide;
            sheet.HeightMm = landscape ? shortSide : longSide;
            sheet.MarginLeftMm = 20;
            sheet.MarginRightMm = 5;
            sheet.MarginTopMm = 12;
            sheet.MarginBottomMm = 5;
            sheet.TitleBlockHeightMm = 55;
            sheet.RightReserveMm = landscape ? 150 : 40;
            sheet.BottomReserveMm = 78;
            return sheet;
        }
    }

    public static class SheetFit
    {
        public static bool Fits(double modelWidthMm, double modelHeightMm, ScaleChoice scale, SheetFormat sheet)
        {
            if (scale == null) throw new ArgumentNullException("scale");
            if (sheet == null) throw new ArgumentNullException("sheet");

            double paperW = GostScale.PaperSize(modelWidthMm, scale.Denominator);
            double paperH = GostScale.PaperSize(modelHeightMm, scale.Denominator);
            return paperW <= sheet.UsableWidthMm + 1e-6 && paperH <= sheet.UsableHeightMm + 1e-6;
        }

        public static bool NeedsShortening(double modelWidthMm, double modelHeightMm, ScaleChoice scale, SheetFormat sheet)
        {
            return !Fits(modelWidthMm, modelHeightMm, scale, sheet);
        }

        public static ViewShortening ComputeShortening(
            double modelLengthMm,
            double modelHeightMm,
            ScaleChoice scale,
            SheetFormat sheet,
            IList<double> featureStations,
            double dimensionReserveMm)
        {
            var result = new ViewShortening();
            result.OriginalLength = modelLengthMm;
            result.RemainingLength = modelLengthMm;
            result.Applied = false;

            double reserved = dimensionReserveMm > 0 ? dimensionReserveMm : 0;
            double layoutWidth = modelLengthMm + reserved;
            double layoutHeight = modelHeightMm + reserved;

            if (Fits(layoutWidth, layoutHeight, scale, sheet))
            {
                result.Reason = "Вид помещается на лист при выбранном масштабе.";
                return result;
            }

            double maxModelWidth = sheet.UsableWidthMm * scale.Denominator - reserved;
            if (maxModelWidth <= 0)
            {
                result.Reason = "Полезная ширина листа недостаточна даже после усечения.";
                return result;
            }

            if (modelLengthMm <= maxModelWidth)
            {
                result.Reason = "Вид не помещается по высоте; усечение длины не применяется.";
                return result;
            }

            double remove = modelLengthMm - maxModelWidth;
            double breakStart;
            double breakEnd;
            ChooseBreak(modelLengthMm, remove, featureStations, out breakStart, out breakEnd);

            result.Applied = true;
            result.BreakStart = breakStart;
            result.BreakEnd = breakEnd;
            result.RemovedLength = breakEnd - breakStart;
            result.RemainingLength = modelLengthMm - result.RemovedLength;
            result.Reason = "Вид не помещается на выбранный формат при выбранном масштабе.";
            return result;
        }

        private static void ChooseBreak(
            double length,
            double remove,
            IList<double> featureStations,
            out double breakStart,
            out double breakEnd)
        {
            double bestStart = length * 0.5 - remove * 0.5;
            double bestEnd = bestStart + remove;
            double bestScore = -1;

            if (featureStations != null && featureStations.Count >= 2)
            {
                var stations = new List<double>(featureStations);
                stations.Sort();
                for (int i = 0; i < stations.Count - 1; i++)
                {
                    double gapStart = stations[i];
                    double gapEnd = stations[i + 1];
                    double gap = gapEnd - gapStart;
                    if (gap <= remove + 20)
                        continue;

                    double start = gapStart + (gap - remove) * 0.5;
                    double end = start + remove;
                    double score = gap;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestStart = start;
                        bestEnd = end;
                    }
                }
            }

            if (bestStart < 0) bestStart = 0;
            if (bestEnd > length) bestEnd = length;
            if (bestEnd <= bestStart)
            {
                bestStart = Math.Max(0, length * 0.5 - remove * 0.5);
                bestEnd = Math.Min(length, bestStart + remove);
            }

            breakStart = bestStart;
            breakEnd = bestEnd;
        }
    }
}
