using GodotXaml.Core.Diagnostics;
using GodotXaml.Core.Metadata;
using GodotXaml.Core.Xscn;

namespace GodotXaml.Core.Tests.Metadata;

// Godot 4.8's betas had a Line3D class that its stable release dropped, so metadata dumped from a beta would let a scene
// name a class the released engine cannot make.
public sealed class BundledStableClassesTests
{
    [Fact]
    public void AClassOnlyTheBetasHadIsUnknown()
    {
        XscnDiagnostic diagnostic = Assert.Single(Parse("Line3D").Diagnostics);

        Assert.Equal(XscnCodes.UnknownClass, diagnostic.Code);
        Assert.Equal(XscnSeverity.Warning, diagnostic.Severity);
    }

    [Fact]
    public void AClassTheStableReleaseKeptIsKnown() => Assert.Empty(Parse("Trail3D").Diagnostics);

    private static XscnParseResult Parse(string type)
    {
        string text = $"""
            <Node Name="Root">
              <{type} Name="Line" />
            </Node>
            """;
        return XscnParser.Parse(text, XscnDocumentKind.Scene, GodotMetadata.LoadBundled("4.8"));
    }
}
