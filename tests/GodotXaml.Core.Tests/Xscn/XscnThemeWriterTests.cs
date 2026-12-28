using GodotXaml.Core.Metadata;
using GodotXaml.Core.Values;
using GodotXaml.Core.Xscn;

namespace GodotXaml.Core.Tests.Xscn;

// A Theme is written grouped by type, whatever layout it was read from (docs/plans/theme-format-rules.md, "Cases").
public sealed class XscnThemeWriterTests
{
    private const string X = "xmlns:x=\"https://github.com/leftos/godot-xaml/format/1\"";

    private static readonly GodotMetadata Metadata = GodotMetadata.LoadBundled("4.7");

    private static readonly GodotMetadata Metadata48 = GodotMetadata.LoadBundled("4.8");

    // What a Theme holds, and what is written for it, each line without the Theme's own indent.
    public static TheoryData<string, string> Cases =>
        new()
        {
            // Any type name is an attribute value; an item name may start with a digit.
            { """<x:Prop Name="0 A-B.é/colors/x" Value="Color(1, 0, 0, 1)" />""", """<x:ThemeType Name="0 A-B.é" Colors.x="1, 0, 0, 1" />""" },
            { """<x:Prop Name="T/colors/0x" Value="Color(1, 0, 0, 1)" />""", """<x:ThemeType Name="T" Colors.0x="1, 0, 0, 1" />""" },
            // Every kind, in ordinal order of the attributes, however the file orders them.
            {
                """
                    <x:Prop Name="T/styles/s" Value="null" />
                    <x:Prop Name="T/icons/i" Value='Resource("res://i.png")' />
                    <x:Prop Name="T/fonts/f" Value='Resource("res://f.ttf")' />
                    <x:Prop Name="T/font_sizes/z" Value="3" />
                    <x:Prop Name="T/constants/c" Value="-2" />
                    <x:Prop Name="T/base_type" Value='&amp;"Label"' />
                    """,
                """
                    <x:ThemeType
                        Name="T"
                        Base="Label"
                        Constants.c="-2"
                        FontSizes.z="3"
                        Fonts.f="res://f.ttf"
                        Icons.i="res://i.png"
                        Styles.s="{x:Null}" />
                    """
            },
            // Names no x:ThemeType can say.
            { """<x:Prop Name="/colors/x" Value="Color(1, 0, 0, 1)" />""", """<x:Prop Name="/colors/x" Value="Color(1, 0, 0, 1)" />""" },
            { """<x:Prop Name="T/odd/x" Value="1" />""", """<x:Prop Name="T/odd/x" Value="1" />""" },
            { """<x:Prop Name="T/base_type/x" Value="1" />""", """<x:Prop Name="T/base_type/x" Value="1" />""" },
            { """<x:Prop Name="T/constants/" Value="1" />""", """<x:Prop Name="T/constants/" Value="1" />""" },
            { """<x:Prop Name="T/constants/a.b" Value="1" />""", """<x:Prop Name="T/constants/a.b" Value="1" />""" },
            { """<x:Prop Name="T/constants/a b" Value="1" />""", """<x:Prop Name="T/constants/a b" Value="1" />""" },
            // One item in two x:Props stays two, in their order.
            {
                """
                    <x:Prop Name="T/constants/b" Value="2" />
                    <x:Prop Name="T/constants/b" Value="1" />
                    <x:Prop Name="T/constants/a" Value="3" />
                    """,
                """
                    <x:ThemeType Name="T" Constants.a="3" />
                    <x:Prop Name="T/constants/b" Value="2" />
                    <x:Prop Name="T/constants/b" Value="1" />
                    """
            },
            { """<x:Prop Name="T/base_type" Value='&amp;"Label"' />""", """<x:ThemeType Name="T" Base="Label" />""" },
            { """<x:ThemeType Name="T" />""", """<x:ThemeType Name="T" />""" },
            { """<x:ThemeType Name="Button" Base="" />""", """<x:ThemeType Name="Button" Base="" />""" },
            // A value that is not of its kind's type.
            { """<x:Prop Name="T/colors/x" Value="5" />""", """<x:Prop Name="T/colors/x" Value="5" />""" },
            { """<x:Prop Name="T/colors/x" Value="null" />""", """<x:Prop Name="T/colors/x" Value="null" />""" },
            { """<x:Prop Name="T/base_type" Value='"Label"' />""", """<x:Prop Name="T/base_type" Value='"Label"' />""" },
            // A lower-case type, whose base_type an attribute of the Theme could name too.
            { """<x:Prop Name="my_type/base_type" Value='"Label"' />""", """<x:Prop Name="my_type/base_type" Value='"Label"' />""" },
            { """<x:Prop Name="my_type/base_type" Value="{K}" />""", """<x:Prop Name="my_type/base_type" Value="{K}" />""" },
            { """<x:Prop Name="my_type/base_type" Value='&amp;"Label"' />""", """<x:ThemeType Name="my_type" Base="Label" />""" },
            { """<x:Prop Name="T/constants/x" Value="1.0" />""", """<x:Prop Name="T/constants/x" Value="1.0" />""" },
            { """<x:Prop Name="T/icons/x" Value='Resource("i.png")' />""", """<x:Prop Name="T/icons/x" Value='Resource("i.png")' />""" },
            { """<x:Prop Name="T/styles/x" Value="null" />""", """<x:ThemeType Name="T" Styles.x="{x:Null}" />""" },
            { """<x:ThemeType Name="T" Sounds.x="res://c.ogg" />""", """<x:ThemeType Name="T" Sounds.x="res://c.ogg" />""" },
            // A name with a fourth part is another name.
            {
                """
                    <x:Prop Name="T/constants/x/y" Value="1" />
                    <x:ThemeType Name="T" Constants.x="2" />
                    """,
                """
                    <x:ThemeType Name="T" Constants.x="2" />
                    <x:Prop Name="T/constants/x/y" Value="1" />
                    """
            },
            // The comments around a type, around its items and on the resource an item holds.
            {
                """
                    <!-- about T -->
                    <x:ThemeType Name="T" Base="Label">
                      <!-- about normal -->
                      <x:ThemeType.Styles.normal>
                        <!-- about the box -->
                        <StyleBoxFlat DrawCenter="False" />
                        <!-- end of normal -->
                      </x:ThemeType.Styles.normal>
                      <x:ThemeType.Fonts.font>
                        <SystemFont />
                      </x:ThemeType.Fonts.font>
                      <!-- end of T -->
                    </x:ThemeType>
                    <!-- end of the theme -->
                    """,
                """
                    <!-- about T -->
                    <x:ThemeType Name="T" Base="Label">
                      <x:ThemeType.Fonts.font>
                        <SystemFont />
                      </x:ThemeType.Fonts.font>
                      <!-- about normal -->
                      <x:ThemeType.Styles.normal>
                        <!-- about the box -->
                        <StyleBoxFlat DrawCenter="False" />
                        <!-- end of normal -->
                      </x:ThemeType.Styles.normal>
                      <!-- end of T -->
                    </x:ThemeType>
                    <!-- end of the theme -->
                    """
            },
            // A comment keeps its x:Prop, after the type's element.
            {
                """
                    <!-- about a -->
                    <x:Prop Name="T/constants/a" Value="1" />
                    <x:Prop Name="T/constants/b" Value="2" />
                    """,
                """
                    <x:ThemeType Name="T" Constants.b="2" />
                    <!-- about a -->
                    <x:Prop Name="T/constants/a" Value="1" />
                    """
            },
            // The types stand among the Theme's other elements by name, ordinal.
            {
                """
                    <x:Prop Name="e/constants/a" Value="1" />
                    <x:ThemeType Name="default_font" Constants.a="1" />
                    <x:ThemeType Name="T-" Constants.a="1" />
                    <x:Prop Name="T/odd" Value="1" />
                    <x:ThemeType Name="T" Constants.a="1" />
                    <Theme.DefaultFont>
                      <SystemFont />
                    </Theme.DefaultFont>
                    """,
                """
                    <x:ThemeType Name="T" Constants.a="1" />
                    <x:Prop Name="T/odd" Value="1" />
                    <x:ThemeType Name="T-" Constants.a="1" />
                    <x:ThemeType Name="default_font" Constants.a="1" />
                    <Theme.DefaultFont>
                      <SystemFont />
                    </Theme.DefaultFont>
                    <x:ThemeType Name="e" Constants.a="1" />
                    """
            },
            // What two items share stays in the table, a key with a dot as the user wrote it.
            {
                """
                    <x:Resources>
                      <StyleBoxFlat x:Key="My.Box" />
                    </x:Resources>
                    <x:Prop Name="T/styles/a" Value="{My.Box}" />
                    <x:Prop Name="U/styles/a" Value="{My.Box}" />
                    """,
                """
                    <x:Resources>
                      <StyleBoxFlat x:Key="My.Box" />
                    </x:Resources>
                    <x:ThemeType Name="T" Styles.a="{My.Box}" />
                    <x:ThemeType Name="U" Styles.a="{My.Box}" />
                    """
            },
        };

    [Theory]
    [MemberData(nameof(Cases))]
    public void AThemeIsWrittenGroupedByType(string input, string expected)
    {
        XscnParseResult read = Read(File(input));

        string written = XscnWriter.Write(read.Document, Metadata);

        Assert.Equal(File(expected), written);
        XscnParseResult again = Read(written);
        Assert.Empty(again.Diagnostics.Select(d => d.Code).Except(read.Diagnostics.Select(d => d.Code)));
        Assert.Equal(Properties(read.Document), Properties(again.Document));
        Assert.Equal(written, XscnWriter.Write(again.Document, Metadata));
    }

    // The marker aside, the version the text is written for changes nothing, sounds included.
    [Theory]
    [MemberData(nameof(Cases))]
    public void TheTextIsTheSameForEveryGodotVersion(string input, string expected)
    {
        XscnDocument document = Read(File(input)).Document;

        Assert.Equal(File(expected).Replace("\"4.7\"", "\"4.8\"", StringComparison.Ordinal), XscnWriter.Write(document, Metadata48));
    }

    // A Theme in the table and one inline on a node are grouped as a root is, and share the root's table.
    [Fact]
    public void AThemeInsideASceneIsGrouped()
    {
        string scene =
            $$"""
                <Control {{X}} x:Godot="4.7" Name="Root">
                  <x:Resources>
                    <StyleBoxFlat x:Key="Box" />
                    <Theme x:Key="Shared">
                      <x:ThemeType Name="T" Styles.a="{Box}" />
                    </Theme>
                  </x:Resources>
                  <Control.Theme>
                    <Theme>
                      <x:ThemeType Name="T" Constants.c="1" Styles.a="{Box}">
                        <x:ThemeType.Styles.b>
                          <StyleBoxEmpty />
                        </x:ThemeType.Styles.b>
                      </x:ThemeType>
                    </Theme>
                  </Control.Theme>
                  <Panel Name="A" Theme="{Shared}" />
                  <Panel Name="B" Theme="{Shared}" />
                </Control>
                """ + "\n";
        string flat = scene
            .Replace("""<x:ThemeType Name="T" Styles.a="{Box}" />""", """<x:Prop Name="T/styles/a" Value="{Box}" />""", StringComparison.Ordinal)
            .Replace(
                """<x:ThemeType Name="T" Constants.c="1" Styles.a="{Box}">""",
                """<x:Prop Name="T/constants/c" Value="1" /><x:Prop Name="T/styles/a" Value="{Box}" /><x:ThemeType Name="T">""",
                StringComparison.Ordinal
            );
        XscnParseResult read = XscnParser.Parse(flat, XscnDocumentKind.Scene, Metadata);
        Assert.Empty(read.Diagnostics);

        Assert.Equal(scene, XscnWriter.Write(read.Document, Metadata));
    }

    // A class the metadata does not know may be anything, so nothing says its properties are a Theme's.
    [Fact]
    public void AResourceOfAnUnknownClassIsNotGrouped()
    {
        string text =
            $$"""
                <MyTheme {{X}} x:Godot="4.7">
                  <x:Prop Name="T/constants/a" Value="1" />
                </MyTheme>
                """ + "\n";

        Assert.Equal(text, XscnWriter.Write(Read(text).Document, Metadata));
    }

    [Fact]
    public void TwoRecordsOfOneTypeCannotBeWritten()
    {
        XscnDocument document = Read(File("""<x:ThemeType Name="T" Constants.a="1" />""")).Document;
        var theme = (XscnResource)document.Root;
        XscnDocument twice = document with { Root = theme with { ThemeTypes = [.. theme.ThemeTypes, .. theme.ThemeTypes] } };

        Assert.Throws<ArgumentException>(() => XscnWriter.Write(twice, Metadata));
    }

    // No element of a theme type holds a resource as a base, so the resource belongs in x:Resources.
    [Fact]
    public void AResourceInPlaceOnABaseCannotBeWritten()
    {
        XscnParseResult read = Read(File("""<Theme.MyType.base_type><StyleBoxEmpty /></Theme.MyType.base_type>"""));
        Assert.Empty(read.Diagnostics);

        Assert.Throws<ArgumentException>(() => XscnWriter.Write(read.Document, Metadata));
    }

    // Text that is not of its kind's type is an error of the file and is no value to group.
    [Fact]
    public void AnInvalidValueIsNotGrouped()
    {
        XscnDocument document = Read(File("""<x:ThemeType Name="T" Colors.x="red" />""")).Document;

        Assert.Equal(
            File(
                """
                <x:ThemeType Name="T" />
                <x:Prop Name="T/colors/x" Value="red" />
                """
            ),
            XscnWriter.Write(document, Metadata)
        );
    }

    private static string File(string content) =>
        $"<Theme {X} x:Godot=\"4.7\">\n" + string.Concat(content.Split('\n').Select(line => "  " + line + "\n")) + "</Theme>\n";

    private static XscnParseResult Read(string text) => XscnParser.Parse(text, XscnDocumentKind.Resource, Metadata);

    // The Theme's properties by name, those of one name in their order.
    private static string[] Properties(XscnDocument document) =>
        [.. ((XscnResource)document.Root).Properties.OrderBy(property => property.GodotName, StringComparer.Ordinal).Select(Describe)];

    private static string Describe(XscnProperty property) =>
        $"{property.GodotName} = {Describe(property.Value)} {Comments(property.LeadingComments)} {Comments(property.TrailingComments)}";

    private static string Describe(XscnValue value) =>
        value switch
        {
            XscnScalar scalar => GodotValueWriter.Write(scalar.Value, ValueWriteOptions.Default),
            XscnInline { Resource: { Type: XscnClassType type } resource } =>
                $"{type.Class.Name} {Comments(resource.LeadingComments)} [{string.Join("; ", resource.Properties.Select(Describe))}]",
            _ => value.ToString(),
        };

    private static string Comments(IEnumerable<string> comments) => string.Concat(comments.Select(comment => $"({comment})"));
}
