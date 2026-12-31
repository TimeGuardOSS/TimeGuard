using System.Text;
using TimeGuard.Service.Storage;

namespace TimeGuard.Service.Tests.Storage;

public sealed class AtomicFileWriterTests
{
    [Fact]
    public void WriteAllText_CreatesDirectory_WritesUtf8WithoutBom_AndLeavesNoTempFiles()
    {
        using var temp = new TempDirectory();
        var path = temp.GetPath("nested", "data.json");
        const string content = "{\"name\":\"Тест\"}";

        AtomicFileWriter.WriteAllText(path, content);

        Assert.True(File.Exists(path));
        var bytes = File.ReadAllBytes(path);
        Assert.False(HasUtf8Bom(bytes));
        Assert.Equal(content, Encoding.UTF8.GetString(bytes));
        Assert.Empty(FindTempFiles(Path.GetDirectoryName(path)!));
    }

    [Fact]
    public void WriteAllText_OverwritesExistingFile()
    {
        using var temp = new TempDirectory();
        var path = temp.GetPath("data.json");
        AtomicFileWriter.WriteAllText(path, "old");
        AtomicFileWriter.WriteAllText(path, "new");

        Assert.Equal("new", File.ReadAllText(path));
        Assert.Empty(FindTempFiles(temp.Root));
    }

    [Fact]
    public void WriteAllText_WhenMoveFails_RemovesTempFileAndKeepsTarget()
    {
        using var temp = new TempDirectory();
        var targetDirectory = temp.GetPath("target");
        Directory.CreateDirectory(targetDirectory);
        var sentinel = Path.Combine(targetDirectory, "keep.txt");
        File.WriteAllText(sentinel, "keep");

        Assert.ThrowsAny<Exception>(() => AtomicFileWriter.WriteAllText(targetDirectory, "data"));

        Assert.True(Directory.Exists(targetDirectory));
        Assert.Equal("keep", File.ReadAllText(sentinel));
        Assert.Empty(FindTempFiles(temp.Root));
    }

    [Fact]
    public void WriteAllText_RejectsBlankPathAndNullContent()
    {
        Assert.ThrowsAny<ArgumentException>(() => AtomicFileWriter.WriteAllText(" ", "data"));
        Assert.Throws<ArgumentNullException>(() => AtomicFileWriter.WriteAllText("data.json", null!));
    }

    private static bool HasUtf8Bom(byte[] bytes) =>
        bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;

    private static string[] FindTempFiles(string directory) =>
        Directory.GetFiles(directory, "*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".tmp", StringComparison.Ordinal))
            .ToArray();
}
