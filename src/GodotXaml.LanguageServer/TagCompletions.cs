using System.Collections.Immutable;
using GodotXaml.Core.Metadata;
using GodotXaml.Core.Xscn;
using GodotXaml.LanguageServer.Protocol;

namespace GodotXaml.LanguageServer;

/// <summary>
/// The names a tag being typed takes, by the element it is in, as the tree reader accepts them: in a node, the node classes,
/// <c>x:Instance</c>, <c>x:Override</c>, <c>x:Connect</c>, <c>x:Prop</c> and the node's property elements; in a resource,
/// <c>x:Prop</c> and its property elements, never a class; on the root, also <c>x:Uids</c> and <c>x:Resources</c>; in a
/// property element, the classes of the property's hint; in <c>x:Resources</c>, the resource classes; in <c>x:Uids</c>,
/// <c>x:Uid</c>. A scene's root is a node class or <c>x:Instance</c>, a resource file's a resource class. A scene prefix
/// takes the scenes of its folder as a scene's root and in a node; an unknown prefix gets none.
/// </summary>
/// <param name="scope">The document.</param>
/// <param name="context">The tag name's context.</param>
internal sealed class TagCompletions(CompletionScope scope, XscnCursorContext context)
{
    private const string NodeClass = "Node";
    private const string ResourceClass = "Resource";

    private static readonly string[] NodeElements = ["x:Instance", "x:Override", "x:Connect", "x:Prop"];
    private static readonly string[] ResourceElements = ["x:Prop"];
    private static readonly string[] RootTables = ["x:Uids", "x:Resources"];

    /// <summary>The candidates.</summary>
    /// <returns>The candidates, or null where the tag takes none.</returns>
    public IEnumerable<CompletionCandidate>? Candidates()
    {
        int lessThan = context.Replace.Start - 1;
        if (lessThan < 0 || scope.Text[lessThan] != '<')
        {
            return null;
        }

        // The elements the tag is in are the context's ancestors.
        ImmutableArray<XscnOpenElement> chain = context.Ancestors;
        if (context.ElementPrefix is { } prefix && prefix != scope.FormatPrefix)
        {
            return TakesNode(chain) ? Scenes(prefix) : null;
        }

        return chain.Length == 0 ? Root() : InElement(chain);
    }

    // The scenes of the folder the root binds a prefix to.
    private IEnumerable<CompletionCandidate>? Scenes(string prefix) =>
        scope.Parse.Document.Namespaces.FirstOrDefault(n => n.Prefix == prefix) is { } bound ? new PathCompletions(scope).Scenes(bound) : null;

    // Whether the tag is a scene's root or a node's child, where a scene can be instanced.
    private bool TakesNode(ImmutableArray<XscnOpenElement> chain)
    {
        if (chain.Length == 0)
        {
            return scope.Kind == XscnDocumentKind.Scene;
        }

        int index = chain.Length - 1;
        XscnOpenElement parent = chain[index];
        return scope.ShapeOf(parent) switch
        {
            ElementShape.ClassElement => !scope.IsResource(chain, index),
            ElementShape.FormatElement => parent.LocalName is "Instance" or "Override",
            ElementShape.SceneTag => true,
            _ => false,
        };
    }

    private IEnumerable<CompletionCandidate> Root() =>
        scope.Kind == XscnDocumentKind.Scene ? scope.Classes(NodeClass).Concat(scope.Keywords(["x:Instance"])) : scope.Classes(ResourceClass);

    private IEnumerable<CompletionCandidate>? InElement(ImmutableArray<XscnOpenElement> chain)
    {
        int index = chain.Length - 1;
        XscnOpenElement parent = chain[index];
        bool isRoot = index == 0;
        return scope.ShapeOf(parent) switch
        {
            ElementShape.ClassElement when scope.IsResource(chain, index) => ResourceChildren(parent, isRoot),
            ElementShape.ClassElement => NodeChildren(parent, isRoot),
            ElementShape.PropertyElement => PropertyValue(parent),
            ElementShape.FormatElement => FormatChildren(parent, isRoot),
            ElementShape.SceneTag => NodeChildren(null, isRoot),
            _ => null,
        };
    }

    private IEnumerable<CompletionCandidate>? FormatChildren(XscnOpenElement parent, bool isRoot) =>
        parent.LocalName switch
        {
            "Resources" => scope.Classes(ResourceClass),
            "Uids" => scope.Keywords(["x:Uid"]),
            "Instance" or "Override" => NodeChildren(null, isRoot),
            ThemeTypeRules.Element => ThemeItemElements(),
            var name when name.StartsWith(ThemeTypeRules.Element + ".", StringComparison.Ordinal) => ThemeItemValue(name),
            _ => null,
        };

    // The property elements of the type's items that hold a resource and that it does not set yet.
    private IEnumerable<CompletionCandidate> ThemeItemElements() =>
        ThemeType() is { } at
            ? ThemeTypeRules
                .ItemsOf(scope.Metadata, at)
                .Where(i => i.Info.Type == "Object" && !at.Set.Contains(i.AttributeName))
                .Select(i => (Name: scope.Prefixed($"x:{ThemeTypeRules.Element}.{i.AttributeName}"), Item: i))
                .Where(i => i.Name is not null)
                .Select(i => Named(i.Name!, scope.TypeName(i.Item.Info.Type, i.Item.Info.HintString)))
            : [];

    // The classes an item's property element holds, by the item's hint.
    private IEnumerable<CompletionCandidate>? ThemeItemValue(string elementName) =>
        ThemeType() is { } at && ThemeTypeRules.FindItem(scope.Metadata, at, elementName[(ThemeTypeRules.Element.Length + 1)..]) is { } item
            ? scope.HintClasses(item.Info.HintString)
            : null;

    private ThemeTypeAt? ThemeType() => scope.FormatPrefix is { } prefix ? ThemeTypeRules.At(scope.Text, context.Replace.Start, prefix) : null;

    // A node's children: the node classes, the x: elements a node takes and, for a node of known class, its property elements.
    private IEnumerable<CompletionCandidate> NodeChildren(XscnOpenElement? node, bool isRoot)
    {
        IEnumerable<CompletionCandidate> children = scope.Classes(NodeClass).Concat(FormatElements(NodeElements, isRoot));
        return node is null ? children : children.Concat(PropertyElements(node));
    }

    // A resource's children: x:Prop and, for a resource of known class, its property elements; a resource holds no class element.
    private IEnumerable<CompletionCandidate> ResourceChildren(XscnOpenElement resource, bool isRoot)
    {
        IEnumerable<CompletionCandidate> format = FormatElements(ResourceElements, isRoot);
        IEnumerable<CompletionCandidate> children = format.Concat(PropertyElements(resource));
        return ThemeTypeRules.IsTheme(scope.Metadata, resource.Class) ? children.Concat(scope.Keywords(["x:ThemeType"])) : children;
    }

    private IEnumerable<CompletionCandidate> FormatElements(string[] names, bool isRoot) => scope.Keywords(isRoot ? names.Concat(RootTables) : names);

    // Owner.Property for each stored property of the owner's class that holds a resource.
    private IEnumerable<CompletionCandidate> PropertyElements(XscnOpenElement owner)
    {
        if (owner.Class is not { } cls)
        {
            return [];
        }

        string tag = owner.LocalName;
        return scope
            .Metadata.PropertiesOf(cls)
            .Where(p => p.IsStored && !p.Name.Contains('/') && HoldsResource(p))
            .Select(p => Named($"{tag}.{p.CSharpName}", scope.TypeName(p.Type, p.ClassName)));
    }

    // A property element's name, its label and its insert alike.
    private static CompletionCandidate Named(string name, string detail) => new(name, CompletionItemKind.Property, detail, name);

    private bool HoldsResource(GodotPropertyInfo property) =>
        property.Type == "Object" && NameRules.HoldsResource(scope.Metadata, property.ClassName);

    // The classes a property element's property holds: those its hint allows, less those it excludes.
    private IEnumerable<CompletionCandidate>? PropertyValue(XscnOpenElement propertyElement)
    {
        string name = propertyElement.LocalName;
        string propertyName = name[(name.IndexOf('.', StringComparison.Ordinal) + 1)..];
        if (propertyElement.Class is not { } owner || scope.Metadata.FindPropertyByCSharpName(owner, propertyName) is not { } property)
        {
            return null;
        }

        return property.Type == "Object" ? scope.HintClasses(property.ClassName) : null;
    }
}
