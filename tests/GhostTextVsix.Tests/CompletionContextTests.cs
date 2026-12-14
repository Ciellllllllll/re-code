using GhostTextVsix.Completion;

namespace GhostTextVsix.Tests;

[TestClass]
public class CompletionContextTests
{
    [TestMethod]
    public void Create_SplitsAroundCaretAndNormalizesNewLines()
    {
        var context = TestContexts.Create("a;\r\n  b|c;\r\nd;\r\n");

        Assert.AreEqual("a;\n", context.Before);
        Assert.AreEqual("  b", context.LinePrefix);
        Assert.AreEqual("c;", context.LineSuffix);
        Assert.AreEqual("d;\n", context.After);
        Assert.IsTrue(context.IsMidLine);
    }

    [TestMethod]
    public void GetFirstLine_StaysFixedWhileWritingNextLines()
    {
        // 1行進むたびに先頭がずれると、サーバーのプロンプトキャッシュが使えなくなる。
        var first = CompletionContext.GetFirstLine(300, 256);

        Assert.AreEqual(64, first);
        Assert.AreEqual(first, CompletionContext.GetFirstLine(301, 256));
        Assert.AreEqual(first, CompletionContext.GetFirstLine(320, 256));
        Assert.AreEqual(128, CompletionContext.GetFirstLine(321, 256));
    }

    [TestMethod]
    public void GetFirstLine_ReadsFromTopInShortFile()
    {
        Assert.AreEqual(0, CompletionContext.GetFirstLine(256, 256));
    }

    [TestMethod]
    public void Advance_MovesCaretToEndOfSuggestion()
    {
        var context = TestContexts.Create("void f() {\n    |\n}\n");

        var next = context.Advance(new Suggestion("    ", "a();\n    b();"));

        Assert.AreEqual("void f() {\n    a();\n", next.Before);
        Assert.AreEqual("    b();", next.LinePrefix);
        Assert.AreEqual("}\n", next.After);
    }
}
