using System.Text.RegularExpressions;
using Microsoft.Build.Evaluation;
using NuGet.Packaging;

namespace NugetInspector;

/// <summary>
/// Detects MSBuild values that expand from host files or environment variables.
/// Those evaluated strings must not be sent to package feeds as package ids or versions.
/// </summary>
internal static class MsBuildHostDisclosure
{
    private static readonly Regex PropertyReference = new(
        @"\$\(([A-Za-z_][A-Za-z0-9._-]*)\)",
        RegexOptions.Compiled);

    /// <summary>
    /// Return true when <paramref name="unevaluated"/> expands using property functions
    /// or environment properties that can disclose host files or environment values.
    /// </summary>
    public static bool WouldDiscloseHostData(Project project, string? unevaluated)
    {
        return WouldDiscloseHostData(
            project: project,
            unevaluated: unevaluated,
            seen: new HashSet<string>(StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Return true when an item include or named metadata would disclose host data.
    /// </summary>
    public static bool ItemWouldDiscloseHostData(Project project, ProjectItem item, params string[] metadataNames)
    {
        if (WouldDiscloseHostData(project, item.UnevaluatedInclude))
            return true;

        foreach (string metadataName in metadataNames)
        {
            ProjectMetadata? metadata = item.GetMetadata(metadataName);
            if (metadata != null && WouldDiscloseHostData(project, metadata.UnevaluatedValue))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Return true when <paramref name="name"/> is safe to use in a package feed request.
    /// </summary>
    public static bool IsSafeToQueryFeed(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return false;

        if (name.Length > 100)
            return false;

        if (name.IndexOfAny(new[] { '/', '\\', '\n', '\r', ' ', '\t' }) >= 0)
            return false;

        return PackageIdValidator.IsValidPackageId(name);
    }

    private static bool WouldDiscloseHostData(Project project, string? unevaluated, HashSet<string> seen)
    {
        if (string.IsNullOrEmpty(unevaluated))
            return false;

        if (ContainsUnsafePropertyFunction(unevaluated))
            return true;

        foreach (Match match in PropertyReference.Matches(unevaluated))
        {
            string name = match.Groups[1].Value;
            if (!seen.Add(name))
                continue;

            ProjectProperty? property = project.GetProperty(name);
            if (property == null)
                continue;

            if (property.IsEnvironmentProperty)
                return true;

            if (WouldDiscloseHostData(project, property.UnevaluatedValue, seen))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Property functions of the form $([Type]::Method(...)) can read files, environment,
    /// the registry, and other host state unless the type is a known-safe intrinsic.
    /// </summary>
    internal static bool ContainsUnsafePropertyFunction(string value)
    {
        int start = 0;
        while (true)
        {
            int idx = value.IndexOf("$([", start, StringComparison.Ordinal);
            if (idx < 0)
                return false;

            int close = value.IndexOf(']', idx + 3);
            if (close < 0)
                return true;

            string typeName = value.Substring(idx + 3, close - (idx + 3));
            if (!IsSafePropertyFunctionType(typeName))
                return true;

            start = close + 1;
        }
    }

    private static bool IsSafePropertyFunctionType(string typeName)
    {
        return typeName.Equals("MSBuild", StringComparison.OrdinalIgnoreCase)
            || typeName.Equals("System.String", StringComparison.OrdinalIgnoreCase)
            || typeName.Equals("System.Convert", StringComparison.OrdinalIgnoreCase)
            || typeName.Equals("System.Math", StringComparison.OrdinalIgnoreCase)
            || typeName.Equals("System.Guid", StringComparison.OrdinalIgnoreCase)
            || typeName.Equals("System.Byte", StringComparison.OrdinalIgnoreCase)
            || typeName.Equals("System.Char", StringComparison.OrdinalIgnoreCase)
            || typeName.Equals("System.Int16", StringComparison.OrdinalIgnoreCase)
            || typeName.Equals("System.Int32", StringComparison.OrdinalIgnoreCase)
            || typeName.Equals("System.Int64", StringComparison.OrdinalIgnoreCase)
            || typeName.Equals("System.UInt16", StringComparison.OrdinalIgnoreCase)
            || typeName.Equals("System.UInt32", StringComparison.OrdinalIgnoreCase)
            || typeName.Equals("System.UInt64", StringComparison.OrdinalIgnoreCase)
            || typeName.Equals("System.Double", StringComparison.OrdinalIgnoreCase)
            || typeName.Equals("System.Decimal", StringComparison.OrdinalIgnoreCase)
            || typeName.Equals("System.Version", StringComparison.OrdinalIgnoreCase)
            || typeName.Equals("System.TimeSpan", StringComparison.OrdinalIgnoreCase)
            || typeName.Equals("System.DateTime", StringComparison.OrdinalIgnoreCase)
            || typeName.Equals("System.StringComparer", StringComparison.OrdinalIgnoreCase)
            || typeName.Equals("System.Text.RegularExpressions.Regex", StringComparison.OrdinalIgnoreCase);
    }
}
