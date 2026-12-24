using System.Collections.Immutable;
using GodotXaml.Core.LoadPaths;

namespace GodotXaml.Core.Tests.LoadPaths;

// Every path a RichTextLabel's BBCode text could hand Godot's ResourceLoader: the text after every ']' up to the next
// '[', then every value after an '=' up to a space or ']' outside quotes, unquoted (4.7.2
// scene/gui/rich_text_label.cpp:5540, 5463-5497, 5590, 6239-6244; 4.8 :5691, 5614-5648, 5741, 6394-6399).
public sealed class GodotBbcodePathsTests
{
    [Theory]
    [InlineData("[img]res://p/evil.tres", new[] { "res://p/evil.tres" })]
    [InlineData("[img]res://p/icon.png[/img]", new[] { "res://p/icon.png", "" })]
    [InlineData("[img=32x32]a.png[/img]", new[] { "a.png", "", "32x32" })]
    [InlineData("[font n='res://p/evil.tres' size=3]", new[] { "", "res://p/evil.tres", "3" })]
    [InlineData("[font name=\"res://p/a b.tres\"]x", new[] { "x", "res://p/a b.tres" })]
    [InlineData("[dropcap f=p/evil.tres]", new[] { "", "p/evil.tres" })]
    [InlineData("[font=res://p/evil.tres", new[] { "res://p/evil.tres" })]
    [InlineData("[img]a\r\nb[/img]", new[] { "a\nb", "" })]
    [InlineData("[b]hello[/b]", new[] { "hello", "" })]
    [InlineData("[font=\"]", new[] { "", "\"]" })]
    [InlineData("[img][/img]", new[] { "" })]
    [InlineData("[img][/img][font=]", new[] { "" })]
    [InlineData("plain text", new string[] { })]
    [InlineData("", new string[] { })]
    public void ListsEveryTextAfterABracketOrEquals(string text, string[] expected)
    {
        Assert.True(GodotBbcodePaths.TryCandidates(text, out ImmutableArray<string> candidates));
        Assert.Equal(expected, candidates);
    }

    [Fact]
    public void RefusesTextWhoseCandidatesWouldPassTheUnitLimit()
    {
        Assert.False(GodotBbcodePaths.TryCandidates(new string(']', 100_000), out ImmutableArray<string> candidates));
        Assert.Empty(candidates);
    }

    [Fact]
    public void KeepsBuildingWhileTheCandidatesFitTheUnitLimit()
    {
        Assert.True(GodotBbcodePaths.TryCandidates(new string(']', 1_000), out ImmutableArray<string> candidates));
        Assert.Equal(1_000, candidates.Length);
    }
}
