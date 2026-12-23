namespace GodotXaml.Core.Projects;

/// <summary>The Godot project settings in a <c>project.godot</c> that the tool reads without Godot.</summary>
public static class GodotProjectSettings
{
    private const string ApplicationSection = "application";

    private const string UseHiddenDataFolderKey = "config/use_hidden_project_data_directory";

    private const string FalseText = "false";

    /// <summary>
    /// Whether Godot keeps the project's data folder hidden, <c>.godot</c>, rather than visible, <c>godot</c>, from the
    /// <c>[application]</c> section's <c>config/use_hidden_project_data_directory</c>.
    /// </summary>
    /// <param name="projectGodotText">The text of a <c>project.godot</c>.</param>
    /// <returns>
    /// False only when the section's last assignment of the key is the literal <c>false</c>; an absent key, any other
    /// value, the key in another section, or a comment naming it gives true, Godot's default.
    /// </returns>
    public static bool UsesHiddenDataFolder(string projectGodotText) =>
        !string.Equals(
            ProjectGodotText.LastAssignment(projectGodotText, ApplicationSection, UseHiddenDataFolderKey),
            FalseText,
            StringComparison.Ordinal
        );
}
