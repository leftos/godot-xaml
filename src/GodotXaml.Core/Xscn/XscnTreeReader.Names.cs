using System.Collections.Immutable;
using GodotXaml.Core.Diagnostics;
using GodotXaml.Core.Values;
using TextSpan = GodotXaml.Core.Diagnostics.TextSpan;

namespace GodotXaml.Core.Xscn;

/// <summary>
/// The names of theme items (<c>{Palette.blood}</c>). Reading a value notes each one that may be a name, and once the
/// document is read the names are resolved against the nearest Theme that encloses them.
/// </summary>
internal sealed partial class XscnTreeReader
{
    // The values that may be names, by the object itself: two invalid values with the same text are equal records.
    private readonly Dictionary<XscnValue, NotedName> noted = new(ReferenceEqualityComparer.Instance);

    private void ReportOrNote(XscnValue value, AttributeText attribute, XscnValueType type, XscnDiagnostic report)
    {
        bool nameSlot = type.VariantType == "Color" || (type.VariantType == "int" && type.Names is null);
        if (!nameSlot || !NoteName(value, attribute, type, report))
        {
            diagnostics.Add(report);
        }
    }

    // Notes a value whose text is a name, with the report it gets if nothing resolves it.
    private bool NoteName(XscnValue value, AttributeText attribute, XscnValueType type, XscnDiagnostic? report)
    {
        // An Object slot reads the {Key} form as a key; a name is that form.
        if (XscnValueText.Read(attribute.Value, ObjectType) is not XscnKeyRef { Key: var name })
        {
            return false;
        }

        int dot = name.LastIndexOf('.');
        if (dot <= 0 || dot == name.Length - 1)
        {
            return false;
        }

        noted[value] = new NotedName(name, name[..dot], name[(dot + 1)..], attribute.ValueSpan, type, report);
        return true;
    }

    // Content that is read and then dropped is reported for why it is dropped; the names in it get no report of their own.
    private void ForgetNames(XscnValue value)
    {
        noted.Remove(value);
        if (value is XscnInline inline)
        {
            ForgetNames(inline.Resource);
        }
    }

    private void ForgetNames(XscnResource resource)
    {
        foreach (XscnProperty property in resource.Properties)
        {
            ForgetNames(property.Value);
        }
    }

    private XscnElement ResolveThemeNames(XscnElement root)
    {
        if (noted.Count == 0)
        {
            return root;
        }

        List<NameUse> uses = CollectUses(root);
        Dictionary<XscnValue, XscnProperty> resolved = new ThemeNameResolver(uses, diagnostics).Resolve();
        XscnElement result = root is XscnNodeElement node ? Rewrite(node, resolved) : Rewrite((XscnResource)root, resolved);
        for (int i = 0; i < resources.Count; i++)
        {
            resources[i] = Rewrite(resources[i], resolved);
        }

        diagnostics.AddRange(noted.Values.Select(name => name.Report).OfType<XscnDiagnostic>());
        return result;
    }

    // Takes each name a Theme reaches off the notes; the ones left are reported as their values were read.
    private List<NameUse> CollectUses(XscnElement root)
    {
        List<NameUse> uses = [];
        ThemeScope? rootScope = root is XscnResource resource ? ScopeOf(resource) : null;
        if (root is XscnNodeElement node)
        {
            Collect(node, uses);
        }
        else
        {
            Collect((XscnResource)root, rootScope, uses);
        }

        foreach (XscnResource entry in resources)
        {
            Collect(entry, rootScope, uses);
        }

        return uses;
    }

    private void Collect(XscnNodeElement node, List<NameUse> uses)
    {
        foreach (XscnProperty property in node.Properties)
        {
            if (property.Value is XscnInline inline)
            {
                Collect(inline.Resource, null, uses);
            }
        }

        foreach (XscnNodeElement child in node.Children)
        {
            Collect(child, uses);
        }
    }

    private void Collect(XscnResource resource, ThemeScope? outer, List<NameUse> uses)
    {
        ThemeScope? own = ScopeOf(resource);
        ThemeScope? scope = own ?? outer;
        foreach (XscnProperty property in resource.Properties)
        {
            if (property.Value is XscnInline inline)
            {
                Collect(inline.Resource, scope, uses);
            }
            else if (scope is not null && noted.TryGetValue(property.Value, out NotedName? name))
            {
                AddUse(property, name, scope, own is not null, uses);
            }
        }
    }

    // An item of the three kinds looks in its own kind; any other Color or int property in colors or constants. An x:Prop
    // that is no such item holds a key, not a name.
    private void AddUse(XscnProperty property, NotedName name, ThemeScope scope, bool onTheme, List<NameUse> uses)
    {
        XscnThemeItemKind? kind = onTheme ? NamedKind(property.GodotName) : null;
        if (kind is null && property.Value is XscnKeyRef)
        {
            return;
        }

        kind ??= KindNamed(name.Type.VariantType == "Color" ? "colors" : "constants");
        noted.Remove(property.Value);
        uses.Add(new NameUse(property.Value, name, scope, kind));
    }

    private static XscnThemeItemKind KindNamed(string godotName) => XscnThemeItemNames.Kinds.First(kind => kind.GodotName == godotName);

    private static XscnThemeItemKind? NamedKind(string godotName) =>
        XscnThemeItemNames.Split(godotName) is { } item && item.Kind.Type.VariantType is "Color" or "int" ? item.Kind : null;

    private ThemeScope? ScopeOf(XscnResource resource) => XscnThemeLayout.IsTheme(metadata, resource.Type) ? new ThemeScope(resource) : null;

    private static XscnNodeElement Rewrite(XscnNodeElement node, Dictionary<XscnValue, XscnProperty> resolved) =>
        node with
        {
            Properties = Rewrite(node.Properties, resolved),
            Children = [.. node.Children.Select(child => Rewrite(child, resolved))],
        };

    private static XscnResource Rewrite(XscnResource resource, Dictionary<XscnValue, XscnProperty> resolved) =>
        resource with
        {
            Properties = Rewrite(resource.Properties, resolved),
        };

    private static ImmutableArray<XscnProperty> Rewrite(ImmutableArray<XscnProperty> properties, Dictionary<XscnValue, XscnProperty> resolved) =>
        [.. properties.Select(property => Rewrite(property, resolved))];

    private static XscnProperty Rewrite(XscnProperty property, Dictionary<XscnValue, XscnProperty> resolved)
    {
        if (property.Value is XscnInline inline)
        {
            return property with { Value = new XscnInline(Rewrite(inline.Resource, resolved)) };
        }

        return resolved.TryGetValue(property.Value, out XscnProperty? named)
            ? property with
            {
                Value = named.Value,
                Reference = named.Reference,
            }
            : property;
    }

    /// <summary>A value whose text may name a theme item.</summary>
    /// <param name="Name">The name, without braces.</param>
    /// <param name="ThemeType">The theme type, the name up to its last dot.</param>
    /// <param name="Item">The item, the name after its last dot.</param>
    /// <param name="Span">The value's text.</param>
    /// <param name="Type">The type the value was read as.</param>
    /// <param name="Report">What is reported when no Theme reaches the value; null when it is a key.</param>
    private sealed record NotedName(string Name, string ThemeType, string Item, TextSpan Span, XscnValueType Type, XscnDiagnostic? Report);

    /// <summary>A name a Theme reaches.</summary>
    /// <param name="Value">The value object the property holds.</param>
    /// <param name="Name">The name.</param>
    /// <param name="Scope">The Theme it names an item of.</param>
    /// <param name="Kind">The kind of item it names.</param>
    private sealed record NameUse(XscnValue Value, NotedName Name, ThemeScope Scope, XscnThemeItemKind Kind);

    // A Theme's items by Godot name, the last of a repeated one, built at the first look-up.
    private sealed class ThemeScope(XscnResource theme)
    {
        private Dictionary<string, XscnProperty>? items;

        public XscnProperty? Find(string godotName)
        {
            if (items is null)
            {
                items = new Dictionary<string, XscnProperty>(StringComparer.Ordinal);
                foreach (XscnProperty property in theme.Properties)
                {
                    items[property.GodotName] = property;
                }
            }

            return items.GetValueOrDefault(godotName);
        }
    }

    // Follows each name to the value at the end of its chain, with a loop and a memo: a chain may be as long as a theme.
    private sealed class ThemeNameResolver
    {
        private readonly List<NameUse> uses;
        private readonly List<XscnDiagnostic> diagnostics;
        private readonly Dictionary<XscnValue, NameUse> byValue = new(ReferenceEqualityComparer.Instance);

        // The property a resolved name leaves: the end value with the name, or the invalid value with none.
        private readonly Dictionary<XscnValue, XscnProperty> resolved = new(ReferenceEqualityComparer.Instance);

        public ThemeNameResolver(List<NameUse> uses, List<XscnDiagnostic> diagnostics)
        {
            this.uses = uses;
            this.diagnostics = diagnostics;
            foreach (NameUse use in uses)
            {
                byValue[use.Value] = use;
            }
        }

        public Dictionary<XscnValue, XscnProperty> Resolve()
        {
            foreach (NameUse use in uses)
            {
                Follow(use);
            }

            return resolved;
        }

        private void Follow(NameUse first)
        {
            List<NameUse> path = [];
            HashSet<NameUse> onPath = new(ReferenceEqualityComparer.Instance);
            NameUse? next = first;
            XscnValue? end = null;
            while (next is not null)
            {
                NameUse use = next;
                if (resolved.TryGetValue(use.Value, out XscnProperty? done))
                {
                    end = done.Value is XscnInvalid ? null : done.Value;
                    break;
                }

                if (!onPath.Add(use))
                {
                    ReportRing(path[path.IndexOf(use)..]);
                    break;
                }

                path.Add(use);
                (next, end) = Step(use);
            }

            foreach (NameUse member in path)
            {
                Settle(member, end);
            }
        }

        // The next name on the chain, or the value the chain ends in; neither when the name has no value.
        private (NameUse? Next, XscnValue? End) Step(NameUse use)
        {
            string target = XscnThemeItemNames.Compose(use.Name.ThemeType, use.Kind, use.Name.Item);
            if (use.Scope.Find(target) is not { } property)
            {
                Fail(use, $"This Theme has no item {target}, which {{{use.Name.Name}}} names.");
                return (null, null);
            }

            if (byValue.TryGetValue(property.Value, out NameUse? next))
            {
                return (next, null);
            }

            if (IsOfKind(property.Value, use.Kind))
            {
                return (null, property.Value);
            }

            if (property.Value is not XscnInvalid)
            {
                string expected = use.Kind.Type.VariantType == "Color" ? "a color" : "a whole number";
                Fail(use, $"{target} is not {expected}, so {{{use.Name.Name}}} cannot stand here.");
            }

            return (null, null);
        }

        private static bool IsOfKind(XscnValue value, XscnThemeItemKind kind) =>
            value is XscnScalar scalar
            && (kind.Type.VariantType == "Color" ? scalar.Value is GodotReal { Kind: GodotRealKind.Color } : scalar.Value is GodotInt);

        private void ReportRing(List<NameUse> ring)
        {
            NameUse first = ring.MinBy(use => use.Name.Span.Start)!;
            Fail(first, $"{{{first.Name.Name}}} leads back to itself, so it has no value.");
        }

        // Reports the name, whose value then holds the message.
        private void Fail(NameUse use, string message)
        {
            diagnostics.Add(new XscnDiagnostic(XscnCodes.UnresolvedThemeName, XscnSeverity.Error, message, use.Name.Span));
            resolved[use.Value] = Invalid(use, message);
        }

        // A name with no value that has not been reported is in error through what it names.
        private void Settle(NameUse use, XscnValue? end)
        {
            if (end is not null)
            {
                resolved[use.Value] = new XscnProperty("", end) { Reference = use.Name.Name };
            }
            else if (!resolved.ContainsKey(use.Value))
            {
                resolved[use.Value] = Invalid(use, $"{{{use.Name.Name}}} names an item that is in error.");
            }
        }

        private static XscnProperty Invalid(NameUse use, string message) => new("", new XscnInvalid("{" + use.Name.Name + "}", message));
    }
}
