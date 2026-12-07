using DatabaseProfiler.App.Services.Connections;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class SchemaScopeCodecTests
{
    [TestMethod]
    public void EncodeCanonical_DeduplicatesSortsAndRemovesWhitespace()
    {
        var encoded = SchemaScopeCodec.EncodeCanonical(new[] { " sales ", "HR", "hr", "Acme" });

        Assert.AreEqual("Acme,HR,sales", encoded);
    }

    [TestMethod]
    public void EncodeCanonical_NullAndEmptySelectionsReturnNull()
    {
        Assert.IsNull(SchemaScopeCodec.EncodeCanonical(null));
        Assert.IsNull(SchemaScopeCodec.EncodeCanonical(Array.Empty<string>()));
        Assert.IsNull(SchemaScopeCodec.NormalizeEncodedCsv(null));
        Assert.AreEqual(0, SchemaScopeCodec.DecodeCsv(" ").Count);
    }

    [TestMethod]
    public void EncodeCanonical_EncodesSpecialCharactersAndUnicode()
    {
        var encoded = SchemaScopeCodec.EncodeCanonical(new[] { "Sales,East", "Données", "Two Words" });

        Assert.AreEqual("Donn%C3%A9es,Sales%2CEast,Two%20Words", encoded);
    }

    [TestMethod]
    public void DecodeCsv_DecodesSortsAndDeduplicates()
    {
        var decoded = SchemaScopeCodec.DecodeCsv("sales%2Ceast,HR,hr");

        CollectionAssert.AreEqual(new[] { "HR", "sales,east" }, decoded.ToArray());
    }

    [TestMethod]
    public void NormalizeEncodedCsv_ReturnsCanonicalEncodedCsv()
    {
        var normalized = SchemaScopeCodec.NormalizeEncodedCsv(" zeta ,Alpha,alpha ");

        Assert.AreEqual("Alpha,zeta", normalized);
    }

    [TestMethod]
    public void RepresentsAllSchemas_ReturnsTrueWhenSetsMatch()
    {
        var result = SchemaScopeCodec.RepresentsAllSchemas(
            "sales%2Ceast,HR",
            new[] { "HR", "sales,east" });

        Assert.IsTrue(result);
    }

    [TestMethod]
    public void RepresentsAllSchemas_ReturnsFalseWhenSubsetSelected()
    {
        var result = SchemaScopeCodec.RepresentsAllSchemas(
            "HR",
            new[] { "HR", "sales,east" });

        Assert.IsFalse(result);
    }

    [TestMethod]
    public void ResolveSelection_AllSomeAndNoneUseDistinctRules()
    {
        var available = new[] { "HR", "Sales" };

        CollectionAssert.AreEqual(
            available,
            SchemaScopeCodec.ResolveSelection([], available, null, selectionWasSubmitted: false).ToArray());
        CollectionAssert.AreEqual(
            new[] { "Sales" },
            SchemaScopeCodec.ResolveSelection(new[] { "Sales" }, available, null, selectionWasSubmitted: true).ToArray());
        Assert.AreEqual(
            0,
            SchemaScopeCodec.ResolveSelection([], available, string.Empty, selectionWasSubmitted: true).Count);
    }

    [TestMethod]
    public void ToDisplayCsv_ReturnsDecodedCanonicalCsv()
    {
        var display = SchemaScopeCodec.ToDisplayCsv("sales%2Ceast,HR");

        Assert.AreEqual("HR,sales,east", display);
    }
}
