using System;
using GodotXaml.Core.Tscn;
using GodotXaml.Core.Values;

namespace GodotXaml.AddonChecks;

// The check that a preview with scripts off leaves no SpinBox a plural_format, whose text Godot 4.8 gives to tr_n: a
// translation's plural rule is an Expression, which can load a script.
public partial class Checks
{
    private const string PluralLines = "format = \"%d item\"\nplural_format = \"%d items\"\n";

    private static readonly TscnProperty SingularFormat = new("format", new GodotString("%d item"));

    private static readonly TscnProperty PluralFormat = new("plural_format", new GodotString("%d items"));

    // C350: plural_format leaves a SpinBox, in the text and in a _bundled, and a node whose class another scene says, with
    // its node_paths entry, while format stays and a node of another class keeps a property of that name.
    private static string APreviewKeepsNoPluralFormatOnASpinBox() =>
        Failures(TypedPluralFailure(), BundledPluralFailure(), UntypedPluralFailure(), PluralPathsFailure());

    private static string TypedPluralFailure() =>
        Failures(
            StrippedPropertiesFailure(
                "a SpinBox",
                ReachTyped("SpinBox", PluralLines + "format_auto_translate_mode = 1\n"),
                "Target",
                SingularFormat,
                new TscnProperty("format_auto_translate_mode", new GodotInt(1))
            ),
            StrippedPropertiesFailure(
                "a Label with a property of that name",
                ReachTyped("Label", PluralLines),
                "Target",
                SingularFormat,
                PluralFormat
            )
        );

    private static string BundledPluralFailure() =>
        StrippedBundledNodesFailure(
            "a _bundled SpinBox",
            "[gd_scene format=3]\n\n[sub_resource type=\"PackedScene\" id=\"PackedScene_b\"]\n_bundled = "
                + Bundled(
                    "\"Root\", \"SpinBox\", \"format\", \"plural_format\"",
                    "\"%d item\", \"%d items\"",
                    1,
                    "-1, -1, 1, 0, -1, 2, 2, 0, 3, 1, 0"
                )
                + "\n\n[node name=\"Root\" type=\"Control\"]\n",
            [-1, -1, 1, 0, -1, 1, 2, 0, 0]
        );

    // An override of a node in an instanced scene, and an instance root.
    private static string UntypedPluralFailure() =>
        Failures(
            StrippedPropertiesFailure("a node of an instanced scene", ReachUntyped(PluralLines), "Target", SingularFormat),
            StrippedPropertiesFailure(
                "an instance root",
                ReachInstance.Replace("name=\"Held\"", "name=\"Target\"", StringComparison.Ordinal) + PluralLines,
                "Target",
                SingularFormat
            )
        );

    private static string PluralPathsFailure()
    {
        string text = ReachTyped("SpinBox", "", "format", "plural_format");
        return StrippedPathsFailure("a SpinBox with node_paths naming both", text, "Target", "format");
    }
}
