using System.Reflection;
using DatabaseProfiler.App.Services.Profiling;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class OracleTableProfilingServiceTests
{
    [TestMethod]
    public void GetMetricSupport_ReturnsNumericSupport_ForNumberType()
    {
        var metricSupport = InvokeGetMetricSupport("NUMBER");

        Assert.IsTrue(GetBoolProperty(metricSupport, "SupportsDistinct"));
        Assert.IsTrue(GetBoolProperty(metricSupport, "SupportsFrequency"));
        Assert.IsTrue(GetBoolProperty(metricSupport, "SupportsMinMax"));
        Assert.IsTrue(GetBoolProperty(metricSupport, "SupportsAverage"));
        Assert.IsTrue(GetBoolProperty(metricSupport, "SupportsStandardDeviation"));
        Assert.IsFalse(GetBoolProperty(metricSupport, "SupportsCharacterLength"));
        Assert.IsNull(GetStringProperty(metricSupport, "ProfileNote"));
    }

    [TestMethod]
    public void GetMetricSupport_DisablesUnsupportedMetrics_ForBlobType()
    {
        var metricSupport = InvokeGetMetricSupport("BLOB");

        Assert.IsFalse(GetBoolProperty(metricSupport, "SupportsDistinct"));
        Assert.IsFalse(GetBoolProperty(metricSupport, "SupportsFrequency"));
        Assert.IsFalse(GetBoolProperty(metricSupport, "SupportsMinMax"));
        Assert.IsFalse(GetBoolProperty(metricSupport, "SupportsAverage"));
        Assert.IsFalse(GetBoolProperty(metricSupport, "SupportsStandardDeviation"));

        var profileNote = GetStringProperty(metricSupport, "ProfileNote");
        Assert.IsFalse(string.IsNullOrWhiteSpace(profileNote));
        StringAssert.Contains(profileNote, "distinct/frequency values");
        StringAssert.Contains(profileNote, "min/max");
        StringAssert.Contains(profileNote, "average/stddev");
    }

    [TestMethod]
    public void IsTemporalType_DetectsDateAndTimestampTypes()
    {
        Assert.IsTrue(InvokeIsTemporalType("DATE"));
        Assert.IsTrue(InvokeIsTemporalType("TIMESTAMP(6)"));
        Assert.IsFalse(InvokeIsTemporalType("VARCHAR2"));
    }

    private static object InvokeGetMetricSupport(string dataType)
    {
        var oracleProfilingType = GetOracleProfilingType();
        var method = oracleProfilingType.GetMethod(
            "GetMetricSupport",
            BindingFlags.Static | BindingFlags.NonPublic);
        Assert.IsNotNull(method);

        var result = method.Invoke(null, [dataType]);
        Assert.IsNotNull(result);
        return result;
    }

    private static bool InvokeIsTemporalType(string dataType)
    {
        var oracleProfilingType = GetOracleProfilingType();
        var method = oracleProfilingType.GetMethod(
            "IsTemporalType",
            BindingFlags.Static | BindingFlags.NonPublic);
        Assert.IsNotNull(method);

        var result = method.Invoke(null, [dataType]);
        Assert.IsNotNull(result);
        return (bool)result;
    }

    private static Type GetOracleProfilingType()
    {
        var oracleProfilingType = typeof(TableProfilingService).Assembly.GetType(
            "DatabaseProfiler.App.Services.Profiling.OracleTableProfilingService",
            throwOnError: false,
            ignoreCase: false);
        Assert.IsNotNull(oracleProfilingType);
        return oracleProfilingType;
    }

    private static bool GetBoolProperty(object instance, string propertyName)
    {
        var property = instance.GetType().GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.IsNotNull(property);

        var value = property.GetValue(instance);
        Assert.IsNotNull(value);
        return (bool)value;
    }

    private static string? GetStringProperty(object instance, string propertyName)
    {
        var property = instance.GetType().GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.IsNotNull(property);

        return property.GetValue(instance) as string;
    }
}
