using DatabaseProfiler.App.Models;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class SchemaSelectionViewModelTests
{
    [TestMethod]
    public void IsVisible_IsFalse_ForMicrosoftAccess()
    {
        var model = new SchemaSelectionViewModel
        {
            ProviderType = DatabaseProviderType.MicrosoftAccess,
            AvailableSchemas = ["main"]
        };

        Assert.IsFalse(model.SupportsSchemaSelection);
        Assert.IsFalse(model.IsVisible);
    }

    [TestMethod]
    public void IsSelected_UsesCaseInsensitiveComparison()
    {
        var model = new SchemaSelectionViewModel
        {
            AvailableSchemas = ["HR", "Sales"],
            SelectedSchemas = ["sales"]
        };

        Assert.IsFalse(model.IsSelected("HR"));
        Assert.IsTrue(model.IsSelected("Sales"));
    }

    [TestMethod]
    public void IsSelectionValid_AllowsNoSelectionOnlyWhenConfigured()
    {
        var model = new SchemaSelectionViewModel
        {
            AvailableSchemas = ["HR"],
            SelectedSchemas = [],
            AllowEmptySelection = false
        };

        Assert.IsFalse(model.IsSelectionValid);
        Assert.IsTrue(new SchemaSelectionViewModel
        {
            AvailableSchemas = ["HR"],
            SelectedSchemas = [],
            AllowEmptySelection = true
        }.IsSelectionValid);
    }

    [TestMethod]
    public void IsSelectionValid_RequiresSelectedSchemaToBeAvailable()
    {
        var model = new SchemaSelectionViewModel
        {
            AvailableSchemas = ["HR"],
            SelectedSchemas = ["Sales"]
        };

        Assert.IsFalse(model.IsSelectionValid);
    }
}
