using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Godot;
using GodotXaml.Core.Tscn;
using GodotXaml.Core.Values;
using ObjectValue = GodotXaml.Core.Values.GodotObject;

namespace GodotXaml.Addon;

/// <summary>
/// Judges every class a preview's document would make Godot create. With scripts off a node's class must be an
/// instantiable node class of Godot's own runtime and a resource's an instantiable resource class of it, a built-in
/// scene's nodes included, so no editor, extension or singleton class is made; a <c>CameraTexture</c>, which turns on the
/// computer's cameras, is refused; and no <c>Object()</c> value is allowed,
/// which makes an object of any class as the text is read (variant_parser.cpp).
/// </summary>
internal static class XscnPreviewClasses
{
    private const string NodeClass = "Node";
    private const string ResourceClass = "Resource";
    private const string CameraClass = "CameraTexture";

    /// <summary>
    /// The API a class <c>ClassDB</c> lists belongs to; a seam the headless checks set to stand in for an extension class,
    /// and set back after.
    /// </summary>
    internal static Func<string, ClassDB.ApiType> ApiTypeOf { get; set; } = EngineApiType;

    /// <summary>Why the document cannot be previewed with scripts off, by the classes it would make.</summary>
    /// <param name="document">The document, before anything of it is stripped or loaded.</param>
    /// <param name="location">The path that names the document in a message.</param>
    /// <returns>Each distinct message once, in document order; none when every class is allowed.</returns>
    internal static IEnumerable<string> Refusals(TscnDocument document, string location) =>
        HeaderRefusals(document)
            .Concat(document.SubResources.SelectMany(SubResourceRefusals))
            .Concat(ResourceValueRefusals(document.Header.Type, document.ResourceProperties))
            .Concat(document.Nodes.SelectMany(NodeRefusals))
            .Concat(document.Connections.SelectMany(connection => connection.Binds).SelectMany(BindRefusals))
            .Distinct(StringComparer.Ordinal)
            .Select(refusal => $"{location} {refusal}; {XscnPreviewInstances.AllowScriptsHint}");

    private static IEnumerable<string> HeaderRefusals(TscnDocument document) =>
        document is { Kind: TscnKind.Resource, Header.Type: { } type } ? ResourceClassRefusals(type) : [];

    // The strip removes a Script class's sub-resource, so its class is not judged; its values still are.
    private static IEnumerable<string> SubResourceRefusals(TscnSubResource sub) =>
        (XscnPreviewScene.IsScriptClass(sub.Type) ? [] : ResourceClassRefusals(sub.Type)).Concat(ResourceValueRefusals(sub.Type, sub.Properties));

    // A resource's Object() values, and the node classes its _bundled names when it is a built-in scene.
    private static IEnumerable<string> ResourceValueRefusals(string? type, ImmutableArray<TscnProperty> properties) =>
        properties.SelectMany(PropertyRefusals).Concat(XscnPreviewBundled.NodeTypes(type, properties).SelectMany(NodeClassRefusals));

    private static IEnumerable<string> NodeRefusals(TscnNode node) =>
        (node.Type is { } type ? NodeClassRefusals(type) : []).Concat(node.Properties.SelectMany(PropertyRefusals));

    private static IEnumerable<string> NodeClassRefusals(string type) =>
        IsRuntimeClass(type, NodeClass) ? [] : [$"holds a node of class {type}, which is not a node class of Godot's own runtime"];

    private static IEnumerable<string> ResourceClassRefusals(string type) =>
        !IsRuntimeClass(type, ResourceClass) ? [$"holds a resource of class {type}, which is not a resource class of Godot's own runtime"]
        : TurnsOnCameras(type) ? [$"holds a resource of class {type}, which turns on the computer's cameras as it is made"]
        : [];

    // CameraTexture's constructor calls CameraServer::set_monitoring_feeds(true) (scene/resources/camera_texture.cpp:148-153,
    // the same in 4.7.2 and 4.8), so making one acts on the machine, before any property is set or anything is drawn.
    private static bool TurnsOnCameras(string type)
    {
        using var typeName = new StringName(type);
        using var cameraName = new StringName(CameraClass);
        return ClassDB.IsParentClass(typeName, cameraName);
    }

    private static IEnumerable<string> PropertyRefusals(TscnProperty property) =>
        ObjectClasses(property.Value).Select(name => $"sets {property.Name} to an Object({name}) value, which makes an object as the text is read");

    private static IEnumerable<string> BindRefusals(GodotValue bind) =>
        ObjectClasses(bind).Select(name => $"binds an Object({name}) value to a connection, which makes an object as the text is read");

    // The class of each Object() value in the value, at any depth; what such a value holds is refused with it.
    private static IEnumerable<string> ObjectClasses(GodotValue? value) =>
        value switch
        {
            ObjectValue objectValue => [objectValue.ClassName],
            GodotArray array => array.Items.SelectMany(ObjectClasses).Concat(ObjectClasses(array.ElementType?.Script)),
            GodotDictionary dictionary => dictionary
                .Entries.SelectMany(entry => ObjectClasses(entry.Key).Concat(ObjectClasses(entry.Value)))
                .Concat(ObjectClasses(dictionary.KeyType?.Script))
                .Concat(ObjectClasses(dictionary.ValueType?.Script)),
            _ => [],
        };

    // ClassExists is asked first, since the API type of a name ClassDB does not list prints an engine error. The bundled
    // metadata is never asked: it lists classes the running Godot may not make.
    private static bool IsRuntimeClass(string type, string baseClass)
    {
        using var typeName = new StringName(type);
        using var baseName = new StringName(baseClass);
        return ClassDB.ClassExists(typeName)
            && ApiTypeOf(type) == ClassDB.ApiType.Core
            && ClassDB.IsParentClass(typeName, baseName)
            && ClassDB.CanInstantiate(typeName);
    }

    private static ClassDB.ApiType EngineApiType(string type)
    {
        using var typeName = new StringName(type);
        return ClassDB.ClassGetApiType(typeName);
    }
}
