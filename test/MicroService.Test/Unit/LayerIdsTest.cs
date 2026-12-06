using MicroService.Service.Services.Layers;
using Xunit;

namespace MicroService.Test.Unit
{
    public class LayerIdsTest
    {
        [Fact(DisplayName = "Layer ids - comma-separated, trimmed, without repeats in any case")]
        public void Parse_ReadsTheIds()
        {
            var ids = LayerIds.Parse(" MN0301, LP-00768 ,mn0301", out var error);

            Assert.Null(error);
            Assert.Equal(["MN0301", "LP-00768"], ids);
        }

        [Fact(DisplayName = "Layer ids - ten is the most")]
        public void Parse_TakesTen()
        {
            var ten = string.Join(',', Enumerable.Range(1, 10).Select(i => $"MN03{i:00}"));

            Assert.Equal(10, LayerIds.Parse(ten, out _)?.Count);
            Assert.Null(LayerIds.Parse(ten + ",MN0311", out var error));
            Assert.Contains("at most 10", error, StringComparison.Ordinal);
        }

        [Theory(DisplayName = "Layer ids - empty, blank or with other characters is an error")]
        [InlineData(null, "comma-separated")]
        [InlineData("", "comma-separated")]
        [InlineData("MN0301,", "comma-separated")]
        [InlineData("MN0301,,MN0302", "comma-separated")]
        [InlineData("MN 0301", "is not an id")]
        [InlineData("LP-00768;drop", "is not an id")]
        [InlineData("ABCDEFGHIJKLMNOPQRSTUVWXYZ", "is not an id")]
        public void Parse_RejectsBadIds(string? text, string message)
        {
            Assert.Null(LayerIds.Parse(text, out var error));
            Assert.Contains(message, error, StringComparison.Ordinal);
        }

        [Fact(DisplayName = "Layer catalog - NTAs and LPC layers have an id field, the others none")]
        public void Catalog_IdFields()
        {
            Assert.Equal("NTA2020", LayerCatalog.Find("NeighborhoodTabulationAreas")?.IdField);
            Assert.Equal("lp_number", LayerCatalog.Find("HistoricDistricts")?.IdField);
            Assert.Equal("lp_number", LayerCatalog.Find("ScenicLandmarks")?.IdField);
            Assert.Null(LayerCatalog.Find("Libraries")?.IdField);
            Assert.Null(LayerCatalog.Find("BoroughBoundaries")?.IdField);
        }
    }
}
