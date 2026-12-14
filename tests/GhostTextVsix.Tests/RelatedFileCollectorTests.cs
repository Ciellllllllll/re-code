using System;
using System.IO;
using System.Linq;
using GhostTextVsix.Completion;

namespace GhostTextVsix.Tests;

[TestClass]
public class RelatedFileCollectorTests
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "re-code-tests-" + Guid.NewGuid().ToString("N"));

    [TestInitialize]
    public void CreateFiles()
    {
        Write(@"src\Player.cpp", "#include \"Player.h\"\n#include \"Math/Vector.h\"\n");
        Write(@"include\Player.h", "class Player;");
        Write(@"src\Math\Vector.h", "struct Vector;");
        Write(@"src\Enemy.cpp", "void enemy();");
        Write(@"src\secrets.h", "#define KEY 1");
    }

    [TestCleanup]
    public void DeleteFiles()
    {
        Directory.Delete(_root, recursive: true);
    }

    [TestMethod]
    public void Collect_PutsMostRelevantFileLast()
    {
        CollectionAssert.AreEqual(new[] { "Enemy.cpp", "Vector.h", "Player.h" }, Collect(maxLength: 1000));
    }

    [TestMethod]
    public void Collect_KeepsMostRelevantFilesWithinLimit()
    {
        CollectionAssert.AreEqual(new[] { "Player.h" }, Collect(maxLength: 20));
    }

    [TestMethod]
    public void Collect_IgnoresIncludesThatAreNotRelativePaths()
    {
        var outside = Path.Combine(_root, @"src\Enemy.cpp");
        var head = $"#include \"{outside}\"\n#include \"http://a/b.h\"\n#include \"a*.h\"\n#include \"Math/Vector.h\"\n";
        var path = Path.Combine(_root, @"src\Other.cpp");

        var files = new RelatedFileCollector().Collect(path, head, Array.Empty<string>(), maxLength: 1000);

        CollectionAssert.AreEqual(new[] { "Vector.h" }, files.Select(file => file.Name).ToArray());
    }

    [TestMethod]
    public void Compact_RemovesCommentsButKeepsStrings()
    {
        var text = RelatedFileCollector.Compact("int a; // x\r\n\r\n/* y\n z */\nauto b = \"http://c\";\n");

        Assert.AreEqual("int a;\nauto b = \"http://c\";", text);
    }

    private string[] Collect(int maxLength)
    {
        var path = Path.Combine(_root, @"src\Player.cpp");
        var recentFiles = new[] { path, Path.Combine(_root, @"src\secrets.h"), Path.Combine(_root, @"src\Enemy.cpp") };
        return new RelatedFileCollector()
            .Collect(path, File.ReadAllText(path), recentFiles, maxLength)
            .Select(file => file.Name)
            .ToArray();
    }

    private void Write(string relativePath, string text)
    {
        var path = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, text);
    }
}
