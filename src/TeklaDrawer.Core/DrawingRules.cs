using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace TeklaDrawer
{
    public sealed class DrawingRules
    {
        public string Name { get; set; }
        public string SheetFormat { get; set; }
        public bool Landscape { get; set; }
        public List<double> AllowedScaleDenominators { get; set; }
        public double? ForcedScaleDenominator { get; set; }
        public double PreferredScaleDenominator { get; set; }
        public double DimensionReserveMm { get; set; }
        public bool ChainDimensionsOnly { get; set; }
        public bool IncludeHoleMarks { get; set; }
        public bool IncludeWeldMarks { get; set; }
        public bool ShortenOnlyWhenViewDoesNotFit { get; set; }
        public double StationToleranceMm { get; set; }
        public double SectionDepthMm { get; set; }

        public DrawingRules()
        {
            Name = "kmd-beam-v1";
            SheetFormat = "A3";
            Landscape = true;
            AllowedScaleDenominators = new List<double>(GostScale.BeamPreferredDenominators);
            PreferredScaleDenominator = 10;
            DimensionReserveMm = 80;
            ChainDimensionsOnly = true;
            IncludeHoleMarks = true;
            IncludeWeldMarks = false;
            ShortenOnlyWhenViewDoesNotFit = true;
            StationToleranceMm = 1.0;
            SectionDepthMm = 200;
        }

        public static DrawingRules DefaultBeamV1()
        {
            return new DrawingRules();
        }

        public DrawingRules Clone()
        {
            return new DrawingRules
            {
                Name = Name,
                SheetFormat = SheetFormat,
                Landscape = Landscape,
                AllowedScaleDenominators = AllowedScaleDenominators != null
                    ? new List<double>(AllowedScaleDenominators)
                    : new List<double>(GostScale.BeamPreferredDenominators),
                ForcedScaleDenominator = ForcedScaleDenominator,
                PreferredScaleDenominator = PreferredScaleDenominator,
                DimensionReserveMm = DimensionReserveMm,
                ChainDimensionsOnly = ChainDimensionsOnly,
                IncludeHoleMarks = IncludeHoleMarks,
                IncludeWeldMarks = IncludeWeldMarks,
                ShortenOnlyWhenViewDoesNotFit = ShortenOnlyWhenViewDoesNotFit,
                StationToleranceMm = StationToleranceMm,
                SectionDepthMm = SectionDepthMm
            };
        }

        public static DrawingRules Load(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("Preset path is required.", "path");
            if (!File.Exists(path))
                throw new FileNotFoundException("Drawing rules preset was not found.", path);

            var json = File.ReadAllText(path);
            return Parse(json);
        }

        public static DrawingRules Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                throw new ArgumentException("Preset JSON is empty.", "json");

            var rules = JsonSerializer.Deserialize<DrawingRules>(json, JsonFixtures.Options);
            if (rules == null)
                throw new InvalidOperationException("Failed to parse drawing rules preset.");

            if (rules.AllowedScaleDenominators == null || rules.AllowedScaleDenominators.Count == 0)
                rules.AllowedScaleDenominators = new List<double>(GostScale.BeamPreferredDenominators);

            if (rules.PreferredScaleDenominator <= 0 || !GostScale.IsStandardDenominator(rules.PreferredScaleDenominator))
                rules.PreferredScaleDenominator = 10;

            if (string.IsNullOrWhiteSpace(rules.SheetFormat))
                rules.SheetFormat = "A3";

            if (rules.StationToleranceMm <= 0)
                rules.StationToleranceMm = 1.0;

            if (rules.DimensionReserveMm <= 0)
                rules.DimensionReserveMm = 80;

            if (rules.SectionDepthMm <= 0)
                rules.SectionDepthMm = 200;

            rules.ChainDimensionsOnly = true;
            rules.IncludeWeldMarks = false;
            rules.ShortenOnlyWhenViewDoesNotFit = true;
            return rules;
        }

        public SheetFormat ResolveSheet()
        {
            return TeklaDrawer.SheetFormat.Parse(SheetFormat, Landscape);
        }
    }
}
