namespace Tiny11Builder.Core;

internal static class WindowsImageIdentity
{
    /// <summary>Windows 10 2004 to 22H2, including Enterprise LTSC 2021. Earlier releases have another servicing base and are not supported.</summary>
    public static bool IsWindows10(WindowsImage image) => image.Version.Major == 10 && image.Version.Build is >= 19041 and <= 19045;

    public static int ServicingBase(int build) => build switch
    {
        // 20H2 to 22H2 are 2004 plus an enablement package, so inbox 19041 tools service all of them.
        >= 19042 and <= 19045 => 19041,
        22631 => 22621,
        26200 or 26300 => 26100,
        _ => build
    };

    public static bool Matches(WindowsImage actual, WindowsImage expected) =>
        actual.Architecture.Equals(expected.Architecture, StringComparison.OrdinalIgnoreCase) &&
        actual.Edition.Equals(expected.Edition, StringComparison.OrdinalIgnoreCase) &&
        actual.Installation.Equals(expected.Installation, StringComparison.OrdinalIgnoreCase) &&
        actual.Version.Major == expected.Version.Major && actual.Version.Minor == expected.Version.Minor &&
        actual.Version.Revision == expected.Version.Revision &&
        ServicingBase(actual.Version.Build) == ServicingBase(expected.Version.Build);
}
