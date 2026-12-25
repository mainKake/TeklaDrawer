using System.IO;
using Xunit;

namespace TeklaDrawer.Core.Tests
{
    public sealed class JsonFixtureTests
    {
        [Fact]
        public void ViewGeometry_RoundtripsThroughJson()
        {
            var original = TestBeams.SampleView();
            var json = JsonFixtures.SerializeViewGeometry(original);
            var restored = JsonFixtures.DeserializeViewGeometry(json);

            Assert.Equal(original.Bounds.Width, restored.Bounds.Width);
            Assert.Equal(original.Parts.Count, restored.Parts.Count);
            Assert.Equal(original.Bolts.Count, restored.Bolts.Count);
            Assert.Equal(original.MainPartId, restored.MainPartId);
            Assert.Equal("1555", restored.Parts.Find(p => p.Id == 20).Position);
        }

        [Fact]
        public void DrawingPlan_RoundtripsThroughJson()
        {
            var plan = new DrawingPlanner().PlanBeam(TestBeams.SampleKmdBeam());
            var json = JsonFixtures.SerializeDrawingPlan(plan);
            var restored = JsonFixtures.DeserializeDrawingPlan(json);

            Assert.Equal(plan.Scale.Label, restored.Scale.Label);
            Assert.Equal(plan.Dimensions.Count, restored.Dimensions.Count);
            Assert.Equal(plan.Sections.Count, restored.Sections.Count);
            Assert.Equal(plan.HoleMarks.Count, restored.HoleMarks.Count);
        }

        [Fact]
        public void DrawingRules_LoadFromPresetFile()
        {
            var path = FindPreset();
            var rules = DrawingRules.Load(path);

            Assert.Equal("kmd-beam-v1", rules.Name);
            Assert.Equal("A3", rules.SheetFormat);
            Assert.True(rules.ChainDimensionsOnly);
            Assert.True(rules.IncludeHoleMarks);
            Assert.False(rules.IncludeWeldMarks);
            Assert.Contains(10, rules.AllowedScaleDenominators);
            Assert.Equal(10, rules.PreferredScaleDenominator);
        }

        [Fact]
        public void SampleFixture_CanBePlanned()
        {
            var fixture = Path.Combine("Fixtures", "sample-beam.json");
            Assert.True(File.Exists(fixture), "Fixture sample-beam.json must be copied to output.");
            var geometry = JsonFixtures.LoadViewGeometry(fixture);
            var plan = new DrawingPlanner().Plan(geometry);
            Assert.NotEmpty(plan.Dimensions);
        }

        private static string FindPreset()
        {
            var local = Path.Combine("presets", "kmd-beam-v1.json");
            if (File.Exists(local))
                return local;
            return Path.GetFullPath(Path.Combine("..", "..", "..", "..", "..", "presets", "kmd-beam-v1.json"));
        }
    }
}
