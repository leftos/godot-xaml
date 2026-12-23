using System.Text;
using GodotXaml.Core.Tests.Values;
using GodotXaml.Core.Tscn;

namespace GodotXaml.Core.Tests.Tscn;

// The files tools/scene-fixtures saves with Godot 4.7.2's text saver under tests/fixtures/scenes/ and with Godot 4.8's
// under tests/fixtures/tscn48/.
public sealed class TscnRoundTripTests
{
    private static readonly string[] Folders = ["scenes", "tscn48"];

    public static TheoryData<string, string> Cases
    {
        get
        {
            TheoryData<string, string> cases = [];
            foreach (string folder in Folders)
            {
                foreach (string file in FilesIn(folder))
                {
                    cases.Add(folder, file);
                }
            }

            return cases;
        }
    }

    private static IEnumerable<string> FilesIn(string folder) =>
        Directory
            .GetFiles(RepoFiles.PathOf("tests", "fixtures", folder))
            .Select(Path.GetFileName)
            .OfType<string>()
            .Where(name => name.EndsWith(".tscn", StringComparison.Ordinal) || name.EndsWith(".tres", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal);

    [Theory]
    [InlineData("scenes", 17)]
    [InlineData("tscn48", 10)]
    public void FindsTheFixtures(string folder, int atLeast)
    {
        int found = FilesIn(folder).Count();
        Assert.True(found >= atLeast, $"only {found} fixtures under tests/fixtures/{folder}");
    }

    // Godot wrote it, so reading it and writing the model back gives the same bytes.
    [Theory]
    [MemberData(nameof(Cases))]
    public void WritesGodotFileBackByteIdentical(string folder, string file)
    {
        byte[] expected = File.ReadAllBytes(RepoFiles.PathOf("tests", "fixtures", folder, file));
        TscnDocument document = TscnReader.Read(new UTF8Encoding(false, true).GetString(expected));
        byte[] written = Encoding.UTF8.GetBytes(TscnWriter.Write(document));
        Assert.Equal(Encoding.UTF8.GetString(expected), Encoding.UTF8.GetString(written));
        Assert.Equal(expected, written);
    }
}
