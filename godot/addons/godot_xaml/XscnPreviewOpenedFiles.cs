using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using GodotXaml.Core.Tscn;
using GodotXaml.Core.Values;

namespace GodotXaml.Addon;

// Judges the resource properties by which Godot opens a file itself, not through a loader, as the property is set or as what
// it holds is drawn. The engine's side, 4.7.2 and 4.8:
// - CompressedTexture2D and its kin open load_path (scene/resources/compressed_texture.cpp, 4.8 streamed_texture.cpp), and
//   VideoStreamTheora opens file (modules/theora/video_stream_theora.cpp). FileAccess::fix_path (core/io/file_access.cpp)
//   opens the file a uid:// is registered to.
// - The SVG reader opens the file an image element names, a network share included, as a DPITexture's _source is drawn and as a
//   glyph of a font's SVG table is shaped.
// - FontFile reads the file font_path names, the property of Godot 3's DynamicFontData, as its data (scene/resources/font.cpp,
//   FontFile::_set).
// - A setter given a value of another type gets it turned into text (core/variant/binder_common.h,
//   VariantCasterAndValidate::cast).
internal static partial class XscnPreviewStrings
{
    private const string FontFileClass = "FontFile";

    // The first Godot whose SVG reader takes any text.
    private static readonly Version SafeDrawingVersion = new(4, 8);

    // Each property that opens a file, the class that has it, and why a value of it, at a place, is refused.
    private static readonly ImmutableArray<(string Property, string BaseClass, Func<string, TscnProperty, string?> Judge)> Openers =
    [
        ("load_path", "Texture", PathRefusal),
        ("file", "VideoStream", PathRefusal),
        ("_source", "DPITexture", DrawingRefusal),
        ("data", FontFileClass, FontRefusal),
        ("font_path", FontFileClass, FontPathRefusal),
    ];

    // What a font that can hold SVG glyphs has in its bytes: the table's name, WOFF's and WOFF2's magic, which compress that
    // name away, and the key a Type 42 font writes its tables after as hex. A Mac resource file holds a font at an offset
    // inside it, so each counts anywhere.
    private static readonly ImmutableArray<byte[]> FontMarks = ["SVG "u8.ToArray(), "wOFF"u8.ToArray(), "wOF2"u8.ToArray(), "/sfnts"u8.ToArray()];

    // Why the resource's properties could make Godot open a file the preview must not; none for a node.
    private static IEnumerable<string> OpenedRefusals(Section section) =>
        section.ResourceType is { } type
            ? section.Properties.SelectMany(property =>
                Openers
                    .Where(opener => opener.Property == property.Name && MayBe(type, opener.BaseClass))
                    .Select(opener => opener.Judge(section.Place, property))
                    .OfType<string>()
            )
            : [];

    // Whether Godot may make a resource of the base class from the class the text names: one nothing here knows may be an old
    // name that Godot maps to another class as it loads.
    private static bool MayBe(string type, string baseClass) => XscnPreviewReferences.Inherits(type, baseClass) != false;

    private static string? PathRefusal(string place, TscnProperty property)
    {
        if (!IsPlainText(property.Value))
        {
            return JoinedRefusal(place, property.Name);
        }

        if (TextOf(property.Value) is not { Length: > 0 } path)
        {
            return null;
        }

        if (IsTooLong(path))
        {
            return $"{place} has a path in {property.Name} that is too long to check; {XscnPreviewInstances.AllowScriptsHint}";
        }

        string? why = Asks(path, folders: null)
            .Select(ask => ask.Refusal ?? RemoteRefusal(ask.Path, ask.Path))
            .FirstOrDefault(refusal => refusal is not null);
        return why is null ? null : $"{place} has a path in {property.Name} that Godot opens: {why}";
    }

    private static string? DrawingRefusal(string place, TscnProperty property) =>
        !IsPlainText(property.Value) ? JoinedRefusal(place, property.Name)
        : TextOf(property.Value)?.Contains("image", StringComparison.OrdinalIgnoreCase) == true
            ? $"{place} has a drawing in {property.Name} that holds the word image, by which Godot could open a file it names; "
                + XscnPreviewInstances.AllowScriptsHint
        : TextOf(property.Value) is { } text && DrawingCrash(place, text) is { } crash ? $"{crash}; {XscnPreviewInstances.AllowScriptsHint}"
        : null;

    /// <summary>
    /// Why Godot can crash as it reads an SVG drawing. Before 4.8 its reader looks for "src" in every style, and with no ';'
    /// after it reads through a null pointer (xmlParseW3CAttribute, thirdparty/thorvg/src/loaders/svg/tvgXmlParser.cpp).
    /// </summary>
    /// <param name="place">How the message names what holds the drawing.</param>
    /// <param name="drawing">The drawing's text.</param>
    /// <returns>The reason, without the hint, or null when it cannot.</returns>
    internal static string? DrawingCrash(string place, string drawing) =>
        Version.Parse(XscnMetadata.EngineMinor()) < SafeDrawingVersion && drawing.Contains("src", StringComparison.Ordinal)
            ? $"{place} has a drawing that holds the text src, on which Godot {XscnMetadata.EngineMinor()} can crash"
            : null;

    private static string? FontRefusal(string place, TscnProperty property) =>
        property.Value switch
        {
            GodotNull => null,
            GodotPackedBytes { Items: var bytes } when !FontMarks.Any(mark => bytes.AsSpan().IndexOf(mark) >= 0) => null,
            GodotPackedBytes => $"{place} has a font in {property.Name} that may hold SVG glyphs, by which Godot could open a file they name; "
                + XscnPreviewInstances.AllowScriptsHint,
            _ => $"{place} has a font in {property.Name} that is not a packed byte array; {XscnPreviewInstances.AllowScriptsHint}",
        };

    // The file's own bytes are not judged, so no path is safe.
    private static string? FontPathRefusal(string place, TscnProperty property) =>
        property.Value is GodotNull || TextOf(property.Value) is { Length: 0 }
            ? null
            : $"{place} has a font file in {property.Name}, whose SVG glyphs could make Godot open a file they name; "
                + XscnPreviewInstances.AllowScriptsHint;

    private static string? TextOf(GodotValue value) =>
        value switch
        {
            GodotString text => text.Value,
            GodotStringName name => name.Value,
            _ => null,
        };
}
