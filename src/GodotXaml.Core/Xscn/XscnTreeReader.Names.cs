using System.Collections.Immutable;
using GodotXaml.Core.Diagnostics;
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
        if (!XscnThemeNames.IsSlot(type) || !NoteName(value, attribute, type, report))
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

        if (!XscnThemeNames.TrySplit(name, out string themeType, out string item))
        {
            return false;
        }

        noted[value] = new NotedName(name, themeType, item, attribute.ValueSpan, type, report);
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
        foreach (XscnThemeReach reach in XscnThemeNames.Reached(root, resources, metadata))
        {
            foreach (XscnProperty property in reach.Resource.Properties)
            {
                if (noted.TryGetValue(property.Value, out NotedName? name))
                {
                    AddUse(property, name, reach, uses);
                }
            }
        }

        return uses;
    }

    // An x:Prop that is no item of the three kinds holds a key, not a name.
    private void AddUse(XscnProperty property, NotedName name, XscnThemeReach reach, List<NameUse> uses)
    {
        if (XscnThemeNames.KindAt(property.GodotName, name.Type, reach.IsTheme) is not { } kind)
        {
            return;
        }

        noted.Remove(property.Value);
        uses.Add(new NameUse(property.Value, name, reach.Scope, kind));
    }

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
    private sealed record NameUse(XscnValue Value, NotedName Name, XscnThemeScope Scope, XscnThemeItemKind Kind);

    // Gives each name the value at the end of its chain, and reports the names that have none.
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
            var chains = new XscnThemeNameChains<NameUse>(Step, ReportRing);
            foreach (NameUse use in uses)
            {
                Settle(use, chains.EndOf(use));
            }

            return resolved;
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

            if (XscnThemeNames.IsOfKind(property.Value, use.Kind))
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
