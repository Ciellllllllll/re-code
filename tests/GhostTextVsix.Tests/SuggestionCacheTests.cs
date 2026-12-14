using GhostTextVsix.Completion;

namespace GhostTextVsix.Tests;

[TestClass]
public class SuggestionCacheTests
{
    private readonly SuggestionCache _cache = new();

    [TestInitialize]
    public void AddSuggestion()
    {
        _cache.Add(TestContexts.Create("int f()|\nint g();\n"), new Suggestion(null, " {\n    return 0;\n}"));
    }

    [TestMethod]
    [DataRow("int f()|\nint g();\n", " {\n    return 0;\n}")]
    [DataRow("int f() {|\nint g();\n", "\n    return 0;\n}")]
    [DataRow("int f() {\n    ret|\nint g();\n", "urn 0;\n}")]
    public void Find_ReturnsRestFromAnyPointOfSuggestion(string code, string expected)
    {
        Assert.AreEqual(expected, _cache.Find(TestContexts.Create(code)).Text);
    }

    [TestMethod]
    [DataRow("int f() const|\nint g();\n")]
    [DataRow("int f()|\nint h();\n")]
    [DataRow("int x;\nint f()|\nint g();\n")]
    public void Find_ReturnsNullInDifferentContext(string code)
    {
        Assert.IsNull(_cache.Find(TestContexts.Create(code)));
    }
}
