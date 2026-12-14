using GhostTextVsix.Completion;

namespace GhostTextVsix.Tests;

[TestClass]
public class SuggestionTests
{
    [TestMethod]
    public void Follow_ReturnsRestWhileTypingAsSuggested()
    {
        var rest = new Suggestion(null, "lth -= amount;").Follow("    Hea", "    Health");

        Assert.AreEqual(" -= amount;", rest.Text);
    }

    [TestMethod]
    public void Follow_ReturnsNullWhenTypedSomethingElse()
    {
        Assert.IsNull(new Suggestion(null, "lth -= amount;").Follow("    Hea", "    Head"));
    }

    [TestMethod]
    public void Follow_ReturnsNullWhenDeletedPastOrigin()
    {
        Assert.IsNull(new Suggestion(null, "lth").Follow("Hea", "He"));
    }

    [TestMethod]
    public void Follow_IgnoresIndentInsertedByEditor()
    {
        // 補完は空白、エディターはタブで字下げした場合。
        var rest = new Suggestion(null, " {\n    return 0;\n}").Follow("int f()", "int f() {\n\t");

        Assert.AreEqual("return 0;\n}", rest.Text);
        Assert.AreEqual("    ", rest.Indent);
    }

    [TestMethod]
    [DataRow("return Health;", "return")]
    [DataRow(" Health;", " Health")]
    [DataRow("->move(x);", "->")]
    [DataRow("\n    next();", "\n    next")]
    [DataRow("体力 = 0;", "体力")]
    public void GetNextWordLength_AdvancesOneWord(string text, string expected)
    {
        Assert.AreEqual(expected, text.Substring(0, new Suggestion(null, text).GetNextWordLength()));
    }
}
