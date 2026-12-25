using Xunit;

namespace TeklaDrawer.Core.Tests
{
    public sealed class GostScaleTests
    {
        [Theory]
        [InlineData(5)]
        [InlineData(10)]
        [InlineData(15)]
        [InlineData(20)]
        [InlineData(25)]
        [InlineData(40)]
        [InlineData(50)]
        [InlineData(75)]
        [InlineData(100)]
        [InlineData(2.5)]
        public void StandardSeries_ContainsGostDenominators(double denominator)
        {
            Assert.True(GostScale.IsStandardDenominator(denominator));
            Assert.StartsWith("1:", GostScale.Format(denominator));
        }

        [Theory]
        [InlineData(3)]
        [InlineData(12)]
        [InlineData(30)]
        [InlineData(0)]
        public void NonStandardScales_AreRejected(double denominator)
        {
            Assert.False(GostScale.IsStandardDenominator(denominator));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => GostScale.FromDenominator(denominator));
        }

        [Fact]
        public void Format_UsesGostNotation()
        {
            Assert.Equal("1:10", GostScale.FromDenominator(10).Label);
            Assert.Equal("1:2.5", GostScale.FromDenominator(2.5).Label);
        }

        [Fact]
        public void SelectLargestFitting_PicksLargestScaleThatFitsA3()
        {
            var sheet = SheetFormat.Parse("A3", landscape: true);
            var scale = GostScale.SelectLargestFitting(2000, 200, sheet, GostScale.BeamPreferredDenominators);

            Assert.True(GostScale.IsStandardDenominator(scale.Denominator));
            Assert.True(SheetFit.Fits(2000, 200, scale, sheet));

            foreach (var smallerDenom in GostScale.BeamPreferredDenominators)
            {
                if (smallerDenom >= scale.Denominator)
                    continue;
                var larger = GostScale.FromDenominator(smallerDenom);
                Assert.False(SheetFit.Fits(2000, 200, larger, sheet));
            }
        }

        [Fact]
        public void Shortening_IsRequiredOnlyWhenViewDoesNotFit()
        {
            var sheet = SheetFormat.Parse("A3", landscape: true);
            var scale = GostScale.FromDenominator(10);

            Assert.False(SheetFit.NeedsShortening(2000, 200, scale, sheet));
            Assert.True(SheetFit.NeedsShortening(20000, 200, scale, sheet));
        }
    }
}
