using GhostTextVsix.Completion;

namespace GhostTextVsix.Tests;

[TestClass]
public class SuggestionBuilderTests
{
    [TestMethod]
    [DataRow("    this->Health = 0;")]
    [DataRow("    *Pointer = 0;")]
    [DataRow("    - 1;")]
    public void Build_KeepsCodeThatLooksLikeProse(string code)
    {
        var suggestion = Build("void f() {\n|\n}\n", code);

        Assert.AreEqual(code, suggestion.Indent + suggestion.Text);
    }

    [TestMethod]
    public void Build_KeepsNestedIndent()
    {
        var suggestion = Build("    if (x)|\n", " {\n        f();\n    }");

        Assert.AreEqual(" {\n        f();\n    }", suggestion.Text);
    }

    [TestMethod]
    [DataRow("void takeDamage(|)", "int Amount) {", "int Amount")]
    [DataRow("foo(|);", "a, b);", "a, b")]
    [DataRow("foo(|)", "bar(a)", "bar(a)")]
    [DataRow("foo(bar(|))", "a)", "a")]
    [DataRow("x[|]", "i] = 0;", "i")]
    [DataRow("log(\"|\")", "hello\", x);", "hello")]
    [DataRow("log(|)", "\")\", x)", "\")\", x")]
    [DataRow("int x = |;", "0;", "0")]
    public void Build_DoesNotDuplicateTextAfterCaret(string code, string generated, string expected)
    {
        Assert.AreEqual(expected, Build(code, generated).Text);
    }

    [TestMethod]
    public void Build_UsesOnlyOneLineInMiddleOfLine()
    {
        Assert.AreEqual("a", Build("foo(|);", "a\nb").Text);
    }

    [TestMethod]
    public void Build_StopsWhenBlockCloses()
    {
        var suggestion = Build("int f()|\n", " {\n    return 0;\n}\nint g() {\n}");

        Assert.AreEqual(" {\n    return 0;\n}", suggestion.Text);
    }

    [TestMethod]
    [DataRow("f() {\n    |\n", "    hit(1);\n    hit(1);\n    hit(1);\n", "hit(1);")]
    [DataRow("f() {\n    hi|\n", "t(1);\n    hit(1);\n    hit(1);\n", "t(1);")]
    public void Build_StopsWhenLineRepeats(string code, string generated, string expected)
    {
        Assert.AreEqual(expected, Build(code, generated).Text);
    }

    [TestMethod]
    public void Build_KeepsRepeatedClosers()
    {
        const string generated = " {\n{\na();\n}\n}";

        Assert.AreEqual(generated, Build("void f()|\n", generated + "\n").Text);
    }

    [TestMethod]
    public void IsComplete_WaitsUntilRepeatedLineEnds()
    {
        var context = TestContexts.Create("f() {\n    |\n");

        Assert.IsFalse(SuggestionBuilder.IsComplete("    hit(1);\n    hit(1);", context));
        Assert.IsTrue(SuggestionBuilder.IsComplete("    hit(1);\n    hit(1);\n", context));
    }

    [TestMethod]
    public void Build_ContinuesToElse()
    {
        const string generated = " {\n    a();\n}\nelse {\n    b();\n}";

        Assert.AreEqual(generated, Build("if (x)|\n", generated + "\nc();").Text);
    }

    [TestMethod]
    public void Build_IgnoresBracesInStringsAndComments()
    {
        const string generated = " {\n    log(\"}\"); // }\n    a();\n}";

        Assert.AreEqual(generated, Build("void f()|\n", generated + "\nb();").Text);
    }

    [TestMethod]
    public void Build_RemovesLinesThatAlreadyFollow()
    {
        var suggestion = Build("void f() {\n    |\n    b();\n}\n", "    a();\n    b();\n}");

        Assert.AreEqual("a();", suggestion.Text);
    }

    [TestMethod]
    [DataRow("    a();\n    b();\n    c();\n", "a();")]
    [DataRow("    if (x) {\n        b();\n    }\n    b();\n    c();\n", "if (x) {\n        b();\n    }")]
    public void Build_StopsAtLineThatAlreadyFollows(string generated, string expected)
    {
        Assert.AreEqual(expected, Build("void f() {\n    |\n\n    b();\n}\n", generated).Text);
    }

    [TestMethod]
    public void Build_ReturnsNullWhenEverythingAlreadyFollows()
    {
        Assert.IsNull(Build("int |\nint f() {\n}\n", "f() {\n}"));
    }

    [TestMethod]
    public void Build_DropsUnfinishedLastLineWhenCutOff()
    {
        var context = TestContexts.Create("void f() {\n    |\n}\n");

        Assert.AreEqual("a();", SuggestionBuilder.Build("    a();\n    unfin", context, isCutOff: true).Text);
    }

    private static Suggestion Build(string code, string generated)
    {
        return SuggestionBuilder.Build(generated, TestContexts.Create(code), isCutOff: false);
    }
}
