using System;
using System.Collections.Generic;

namespace TeklaDrawer
{
    public sealed class SheetRect
    {
        public double Left;
        public double Bottom;
        public double Right;
        public double Top;

        public SheetRect()
        {
        }

        public SheetRect(double left, double bottom, double right, double top)
        {
            Left = left;
            Bottom = bottom;
            Right = right;
            Top = top;
        }

        public double Width { get { return Right - Left; } }
        public double Height { get { return Top - Bottom; } }
        public bool Valid { get { return Width > 0 && Height > 0; } }

        public bool Contains(double x, double y, double tolerance)
        {
            double tol = tolerance > 0 ? tolerance : 0;
            return x >= Left - tol && x <= Right + tol && y >= Bottom - tol && y <= Top + tol;
        }

        public bool Contains(SheetRect other, double tolerance)
        {
            if (other == null)
                return false;
            return Contains(other.Left, other.Bottom, tolerance) && Contains(other.Right, other.Top, tolerance);
        }

        public bool Overlaps(SheetRect other, double gap)
        {
            if (other == null)
                return false;
            double pad = gap > 0 ? gap : 0;
            return Left < other.Right + pad
                && Right + pad > other.Left
                && Bottom < other.Top + pad
                && Top + pad > other.Bottom;
        }
    }

    public sealed class ViewPlacement
    {
        public string Role;
        public string Title;
        public double OriginX;
        public double OriginY;
        public double FrameLeft;
        public double FrameBottom;
        public double FrameWidth;
        public double FrameHeight;
        public double ScaleDenominator;

        public SheetRect Frame
        {
            get { return new SheetRect(FrameLeft, FrameBottom, FrameLeft + FrameWidth, FrameBottom + FrameHeight); }
        }
    }

    /// <summary>
    /// Places drawing views in sheet millimetres inside the free area that remains
    /// after margins, the title block and the KMD specification tables.
    /// View.Origin is the view coordinate-system origin on the sheet, not the frame corner.
    /// </summary>
    public static class SheetLayout
    {
        public const double ViewGapMm = 12;
        public const double DimensionPadMm = 16;
        public const double NotesReserveMm = 70;

        public static SheetRect FreeArea(SheetFormat sheet)
        {
            if (sheet == null) throw new ArgumentNullException("sheet");
            return new SheetRect(
                sheet.MarginLeftMm,
                sheet.MarginBottomMm + sheet.BottomReserveMm,
                sheet.WidthMm - sheet.MarginRightMm - sheet.RightReserveMm,
                sheet.HeightMm - sheet.MarginTopMm);
        }

        public static SheetRect SectionArea(SheetFormat sheet)
        {
            var free = FreeArea(sheet);
            double right = Math.Min(free.Right, sheet.WidthMm - sheet.MarginRightMm - sheet.RightReserveMm - NotesReserveMm);
            if (right <= free.Left + 40)
                right = free.Right;
            return new SheetRect(free.Left, free.Bottom, right, free.Top);
        }

        public static SheetRect SheetBounds(SheetFormat sheet)
        {
            if (sheet == null) throw new ArgumentNullException("sheet");
            return new SheetRect(0, 0, sheet.WidthMm, sheet.HeightMm);
        }

        public static void Apply(DrawingPlan plan, DrawingRules rules)
        {
            if (plan == null) throw new ArgumentNullException("plan");
            rules = rules ?? DrawingRules.DefaultBeamV1();
            if (plan.Scale == null || plan.Scale.Denominator <= 0)
                return;

            var sheet = SheetFormat.Parse(plan.SheetFormat, rules.Landscape);
            var free = FreeArea(sheet);
            plan.FreeArea = free;
            plan.SheetWidthMm = sheet.WidthMm;
            plan.SheetHeightMm = sheet.HeightMm;

            double scale = plan.Scale.Denominator;
            var sections = new List<ViewPlan>();
            var mains = new List<ViewPlan>();
            foreach (var view in OrderViews(plan.Views))
            {
                if (view == null)
                    continue;
                if (string.Equals(view.Role, "Section", StringComparison.OrdinalIgnoreCase))
                    sections.Add(view);
                else
                    mains.Add(view);
            }

            var sectionArea = SectionArea(sheet);
            double sectionBandTop = free.Bottom;
            if (sections.Count > 0)
            {
                double cursorLeft = sectionArea.Left;
                double rowBottom = sectionArea.Bottom;
                double rowHeight = 0;
                foreach (var section in sections)
                {
                    var size = FitSize(MeasurePaperSize(section, plan, scale), sectionArea);
                    if (cursorLeft + size.Width > sectionArea.Right + 1e-6 && cursorLeft > sectionArea.Left + 1e-6)
                    {
                        cursorLeft = sectionArea.Left;
                        rowBottom += rowHeight + ViewGapMm;
                        rowHeight = 0;
                    }

                    PlaceView(section, cursorLeft, rowBottom, size.Width, size.Height, scale);
                    if (section.Sections != null)
                    {
                        foreach (var request in section.Sections)
                        {
                            if (request == null || section.Placement == null)
                                continue;
                            request.SheetX = section.Placement.OriginX;
                            request.SheetY = section.Placement.OriginY;
                        }
                    }

                    cursorLeft += size.Width + ViewGapMm;
                    if (size.Height > rowHeight)
                        rowHeight = size.Height;
                }

                sectionBandTop = rowBottom + rowHeight + ViewGapMm;
            }

            double mainFloor = Math.Max(free.Bottom, sectionBandTop);
            double mainBand = Math.Max(24, free.Top - mainFloor);
            double gapTotal = mains.Count > 1 ? ViewGapMm * (mains.Count - 1) : 0;
            double slot = mains.Count > 0 ? Math.Max(20, (mainBand - gapTotal) / mains.Count) : mainBand;
            double cursorTop = free.Top;
            foreach (var view in mains)
            {
                var size = FitSize(MeasurePaperSize(view, plan, scale), free);
                if (size.Height > slot)
                    size.Height = slot;

                double frameBottom = cursorTop - size.Height;
                if (frameBottom < mainFloor)
                    frameBottom = mainFloor;

                PlaceView(view, free.Left, frameBottom, size.Width, size.Height, scale);
                cursorTop = frameBottom - ViewGapMm;
            }

            plan.ViewsInsideFreeArea = AllViewsInside(plan, free) && !FramesOverlap(plan);
        }

        private static PaperSize FitSize(PaperSize size, SheetRect free)
        {
            if (size.Width > free.Width)
                size.Width = free.Width;
            if (size.Height > free.Height)
                size.Height = free.Height;
            return size;
        }

        public static bool AllViewsInside(DrawingPlan plan, SheetRect free)
        {
            if (plan == null || plan.Views == null || free == null)
                return false;

            foreach (var view in plan.Views)
            {
                if (view == null || view.Placement == null)
                    return false;
                if (!free.Contains(view.Placement.Frame, 0.5))
                    return false;
                double scale = view.Placement.ScaleDenominator > 0 ? view.Placement.ScaleDenominator : 1;
                double modelLeft = view.Placement.OriginX + (view.ModelBounds.Valid ? view.ModelBounds.Left / scale : 0);
                double modelBottom = view.Placement.OriginY + (view.ModelBounds.Valid ? view.ModelBounds.Bottom / scale : 0);
                if (!free.Contains(modelLeft, modelBottom, 8))
                    return false;
            }

            return plan.Views.Count > 0;
        }

        public static bool FramesOverlap(DrawingPlan plan)
        {
            if (plan == null || plan.Views == null)
                return false;

            for (int i = 0; i < plan.Views.Count; i++)
            {
                var a = plan.Views[i] != null ? plan.Views[i].Placement : null;
                if (a == null)
                    continue;
                for (int j = i + 1; j < plan.Views.Count; j++)
                {
                    var b = plan.Views[j] != null ? plan.Views[j].Placement : null;
                    if (b == null)
                        continue;
                    if (a.Frame.Overlaps(b.Frame, 0.5))
                        return true;
                }
            }

            return false;
        }

        private static List<ViewPlan> OrderViews(List<ViewPlan> views)
        {
            var ordered = new List<ViewPlan>();
            if (views == null)
                return ordered;

            AddRole(views, ordered, "Front");
            AddRole(views, ordered, "Longitudinal");
            foreach (var view in views)
            {
                if (view != null && string.Equals(view.Role, "Section", StringComparison.OrdinalIgnoreCase))
                    ordered.Add(view);
            }

            foreach (var view in views)
            {
                if (view != null && !ordered.Contains(view))
                    ordered.Add(view);
            }

            return ordered;
        }

        private static void AddRole(List<ViewPlan> views, List<ViewPlan> ordered, string role)
        {
            foreach (var view in views)
            {
                if (view != null && string.Equals(view.Role, role, StringComparison.OrdinalIgnoreCase))
                    ordered.Add(view);
            }
        }

        private struct PaperSize
        {
            public double Width;
            public double Height;
        }

        private static PaperSize MeasurePaperSize(ViewPlan view, DrawingPlan plan, double scale)
        {
            double modelW = view.ModelBounds.Valid ? view.ModelBounds.Width : 100;
            double modelH = view.ModelBounds.Valid ? view.ModelBounds.Height : 100;
            if (view.Shortening != null && view.Shortening.Applied && view.Shortening.RemainingLength > 0
                && !string.Equals(view.Role, "Section", StringComparison.OrdinalIgnoreCase))
            {
                modelW = Math.Min(modelW, view.Shortening.RemainingLength);
            }
            else if (plan.ShorteningApplied && plan.Shortening != null && plan.Shortening.RemainingLength > 0
                && (string.Equals(view.Role, "Front", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(view.Role, "Longitudinal", StringComparison.OrdinalIgnoreCase)))
            {
                modelW = Math.Min(modelW, plan.Shortening.RemainingLength);
            }

            var size = new PaperSize();
            size.Width = modelW / scale + DimensionPadMm * 2;
            size.Height = modelH / scale + DimensionPadMm * 2;
            if (string.Equals(view.Role, "Section", StringComparison.OrdinalIgnoreCase))
            {
                if (size.Width < 36) size.Width = 36;
                if (size.Height < 40) size.Height = 40;
            }
            else
            {
                if (size.Width < 36) size.Width = 36;
                if (size.Height < 44) size.Height = 44;
            }
            return size;
        }

        private static void PlaceView(
            ViewPlan view,
            double frameLeft,
            double frameBottom,
            double frameWidth,
            double frameHeight,
            double scale)
        {
            double left = view.ModelBounds.Valid ? view.ModelBounds.Left : 0;
            double bottom = view.ModelBounds.Valid ? view.ModelBounds.Bottom : 0;

            var placement = new ViewPlacement();
            placement.Role = view.Role;
            placement.Title = view.Title;
            placement.FrameLeft = frameLeft;
            placement.FrameBottom = frameBottom;
            placement.FrameWidth = frameWidth;
            placement.FrameHeight = frameHeight;
            placement.ScaleDenominator = scale;
            placement.OriginX = frameLeft + DimensionPadMm - left / scale;
            placement.OriginY = frameBottom + DimensionPadMm - bottom / scale;
            view.Placement = placement;
        }
    }
}
