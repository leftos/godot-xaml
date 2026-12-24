using System;
using System.Collections.Generic;
using System.Linq;
using GodotXaml.Core.Tscn;
using GodotXaml.Core.Values;
using ObjectValue = GodotXaml.Core.Values.GodotObject;

namespace GodotXaml.Addon;

/// <summary>
/// Finds text in a preview's document that Godot would read back as other text than the document holds, by its text
/// loader or by its C# API. With scripts off the preview judges names, types and paths from the document, asks Godot's C#
/// API about them, and has Godot load what <see cref="TscnWriter"/> writes of it, so a name that changes between any two
/// of these would pass unjudged.
/// </summary>
/// <remarks>
/// Four things change it. Godot's text loader decodes each quoted string once with String::append_utf8, which drops one
/// leading byte order mark (4.7.2 core/variant/variant_parser.cpp:401-406, core/string/ustring.cpp:1756-1766; the same in
/// 4.8): text that starts with several keeps the others, and is refused as well. The C# API passes strings through
/// String::append_utf16, which drops a leading U+FEFF too, and also drops a leading U+FFFE and swaps the bytes of all
/// that follows (4.7.2 ustring.cpp:2027-2042), where the text loader keeps that text as it is. A header field the writer
/// does not escape ends at a quote in it. And the writer's c_escape turns U+0007 and U+000B into \a and \v, which Godot's
/// string reader has no meaning for and reads as the letters.
/// </remarks>
internal static class XscnPreviewText
{
    private const char ByteOrderMark = '\uFEFF';
    private const char SwappedByteOrderMark = '\uFFFE';

    // How TscnWriter writes a string between its quotes.
    private enum Form
    {
        // As it is.
        Raw,

        // String::c_escape.
        CEscaped,

        // String::c_escape_multiline, only the quote and the backslash.
        Multiline,

        // As Multiline, for the id of a resource reference, which is no text of the document, or for the uid beside a path.
        Reference,

        // As Reference, for the path of a Resource() value, or the uid of one with no path.
        ReferencePath,
    }

    /// <summary>Whether Godot reads any string of the document as other text than the document holds.</summary>
    /// <param name="document">The document, before anything of it is stripped or loaded.</param>
    /// <returns>True when what the preview judges of it is not what Godot would load.</returns>
    internal static bool ReadsDifferently(TscnDocument document) =>
        RawFields(document)
            .Concat(EscapedFields(document))
            .Concat(document.Nodes.SelectMany(node => Written(Form.Multiline, node.InstancePlaceholder)))
            .Concat(Properties(document).SelectMany(property => Written(Form.Multiline, property.Name)))
            .Concat(Values(document).SelectMany(Strings))
            .Any(Changes);

    /// <summary>Every property line of the document: its nodes', its sub-resources' and its resource's.</summary>
    /// <param name="document">The document.</param>
    /// <returns>The properties.</returns>
    internal static IEnumerable<TscnProperty> Properties(TscnDocument document) =>
        document
            .Nodes.SelectMany(node => node.Properties)
            .Concat(document.SubResources.SelectMany(sub => sub.Properties))
            .Concat(document.ResourceProperties);

    /// <summary>Every value the text loader builds from the document but a node's <c>instance=</c>.</summary>
    /// <param name="document">The document.</param>
    /// <returns>Each property's value and each connection's bound arguments.</returns>
    internal static IEnumerable<GodotValue> PropertyAndBindValues(TscnDocument document) =>
        Properties(document).Select(property => property.Value).Concat(document.Connections.SelectMany(connection => connection.Binds));

    /// <summary>
    /// Every text in the value, at any depth: each String, StringName, NodePath, PackedStringArray item, dictionary key and
    /// property name in it, but not what a resource reference names its resource by.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns>The texts, as the document holds them.</returns>
    internal static IEnumerable<string> Texts(GodotValue value) =>
        Strings(value).Where(written => written.Form is not (Form.Reference or Form.ReferencePath)).Select(written => written.Text);

    /// <summary>
    /// What every resource reference of the document names its resource by, at any depth, a node's <c>instance=</c> and the
    /// types of containers included: a <c>Resource()</c> value's uid and path, and the id of any other.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <returns>The texts, as the document holds them.</returns>
    internal static IEnumerable<string> References(TscnDocument document) => ReferenceTexts(document).Select(written => written.Text);

    /// <summary>
    /// The path of every <c>Resource()</c> value of the document, where <see cref="References"/> finds them, or the uid of a
    /// value with no path. A uid beside a path is left out: Godot falls back to the path when it reads no id in that uid.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <returns>The paths, as the document holds them.</returns>
    internal static IEnumerable<string> ReferencePaths(TscnDocument document) =>
        ReferenceTexts(document).Where(written => written.Form == Form.ReferencePath).Select(written => written.Text);

    private static IEnumerable<(Form Form, string Text)> ReferenceTexts(TscnDocument document) =>
        Values(document).SelectMany(Strings).Where(written => written.Form is Form.Reference or Form.ReferencePath);

    private static IEnumerable<GodotValue> Values(TscnDocument document) =>
        PropertyAndBindValues(document).Concat(document.Nodes.Select(node => node.Instance).OfType<GodotValue>());

    // The fields TscnWriter.Quoted writes: the header's type, script_class and uid, an ext_resource's type, uid, path and
    // id, a sub_resource's type and id, and a node's type.
    private static IEnumerable<(Form Form, string Text)> RawFields(TscnDocument document) =>
        Written(Form.Raw, document.Header.Type, document.Header.ScriptClass, document.Header.Uid)
            .Concat(document.ExtResources.SelectMany(ext => Written(Form.Raw, ext.Type, ext.Uid, ext.Path, ext.Id)))
            .Concat(document.SubResources.SelectMany(sub => Written(Form.Raw, sub.Type, sub.Id)))
            .Concat(document.Nodes.SelectMany(node => Written(Form.Raw, node.Type)));

    private static IEnumerable<(Form Form, string Text)> EscapedFields(TscnDocument document) =>
        document
            .Nodes.SelectMany(node => Written(Form.CEscaped, [node.Name, node.Parent, node.Owner, .. node.Groups, .. node.NodePaths]))
            .Concat(
                document.Connections.SelectMany(connection =>
                    Written(Form.CEscaped, connection.Signal, connection.From, connection.To, connection.Method)
                )
            )
            .Concat(document.Editables.SelectMany(editable => Written(Form.CEscaped, editable.Path)));

    // Every string in the value, at any depth, each in the form GodotValueWriter writes it in. A class name is an
    // identifier in both readers.
    private static IEnumerable<(Form Form, string Text)> Strings(GodotValue value) =>
        value switch
        {
            GodotArray array => array.Items.SelectMany(Strings).Concat(TypeStrings(array.ElementType)),
            GodotDictionary dictionary => dictionary
                .Entries.SelectMany(entry => Strings(entry.Key).Concat(Strings(entry.Value)))
                .Concat(TypeStrings(dictionary.KeyType))
                .Concat(TypeStrings(dictionary.ValueType)),
            ObjectValue objectValue => objectValue.Properties.SelectMany(property =>
                Written(Form.Multiline, property.Name).Concat(Strings(property.Value))
            ),
            _ => OwnStrings(value),
        };

    private static IEnumerable<(Form Form, string Text)> OwnStrings(GodotValue value) =>
        value switch
        {
            GodotString text => Written(Form.Multiline, text.Value),
            GodotStringName name => Written(Form.CEscaped, name.Value),
            GodotNodePath path => Written(Form.CEscaped, path.Path),
            GodotPackedStrings strings => Written(Form.CEscaped, [.. strings.Items]),
            GodotResourceRef reference => Written(Form.Reference, reference.Id),
            GodotPathRef { Path: { } path } reference => Written(Form.Reference, reference.Uid).Concat(Written(Form.ReferencePath, path)),
            GodotPathRef reference => Written(Form.ReferencePath, reference.Uid),
            _ => [],
        };

    private static IEnumerable<(Form Form, string Text)> TypeStrings(GodotTypeRef? type) => type?.Script is { } script ? Strings(script) : [];

    private static IEnumerable<(Form Form, string Text)> Written(Form form, params string?[] texts) =>
        texts.OfType<string>().Select(text => (form, text));

    private static bool Changes((Form Form, string Text) written) =>
        written.Text.StartsWith(ByteOrderMark)
        || written.Text.StartsWith(SwappedByteOrderMark)
        || written.Form switch
        {
            Form.Raw => written.Text.AsSpan().IndexOfAny("\"\\\r\n") >= 0,
            Form.CEscaped => written.Text.AsSpan().IndexOfAny('\a', '\v') >= 0,
            _ => false,
        };
}
