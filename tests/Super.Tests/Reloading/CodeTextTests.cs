namespace Super.Tests.Reloading;

public class CodeTextTests
{
    private const string Code = "class A { int B() => 1 + 2; }";

    [Theory]
    [InlineData("class A\n{\n    int B() => 1 + 2;\n}\n")]
    [InlineData("class A { int B() => 1 + 2; } // done")]
    [InlineData("/* a\n note */ class A { int /* here */ B() => 1 + 2; }")]
    [InlineData("\uFEFFclass A\r\n{ int B() => 1 + 2; }")]
    [InlineData("/// <summary>Says \"hi</summary>\nclass A { int B() => 1 + 2; }")]
    public void Comments_and_layout_do_not_count(string same) => Assert.Equal(CodeText.Hash(Code), CodeText.Hash(same));

    [Theory]
    [InlineData("class A { int B() => 1 + 3; }")]
    [InlineData("class A { intB() => 1 + 2; }")]
    [InlineData("class A { }")]
    [InlineData("")]
    public void Code_counts(string other) => Assert.NotEqual(CodeText.Hash(Code), CodeText.Hash(other));

    [Fact]
    public void A_space_that_splits_an_operator_counts() =>
        Assert.NotEqual(CodeText.Hash("a = b - -c;"), CodeText.Hash("a = b --c;"));

    [Theory]
    [InlineData("var a = \"x  y\";", "var a = \"x y\";")]
    [InlineData("var a = \"http://a\";", "var a = \"http://b\";")]
    [InlineData("var a = \"\\\"//a\";", "var a = \"\\\"//b\";")]
    [InlineData("var a = @\"c:\\\" + b; // one", "var a = @\"c:\\\" + c; // one")]
    [InlineData("var a = @\"say \"\"//a\"\" now\";", "var a = @\"say \"\"//b\"\" now\";")]
    [InlineData("var a = $@\"\\\" + \"//a\";", "var a = $@\"\\\" + \"//b\";")]
    [InlineData("var a = \"\"\"a \" //b\"\"\";", "var a = \"\"\"a \" //c\"\"\";")]
    [InlineData("var a = '\"'; var b = \"//a\";", "var a = '\"'; var b = \"//b\";")]
    [InlineData("var a = '\\''; var b = \"//a\";", "var a = '\\''; var b = \"//b\";")]
    [InlineData("var a = \"\"; var b = \"//a\";", "var a = \"\"; var b = \"//b\";")]
    public void What_a_string_holds_counts(string one, string other) => Assert.NotEqual(CodeText.Hash(one), CodeText.Hash(other));

    [Fact]
    public void A_comment_after_a_string_does_not_count() =>
        Assert.Equal(CodeText.Hash("a(@\"c:\\\", '\"', \"\"\"b\"\"\"); // one"), CodeText.Hash("a(@\"c:\\\", '\"', \"\"\"b\"\"\"); // two"));

    [Theory]
    [InlineData("var a = \"never closed")]
    [InlineData("var a = 'x")]
    [InlineData("/* never closed")]
    [InlineData("var a = \"\"\"open")]
    [InlineData("var a = \"ends in \\")]
    [InlineData("var a = @\"open")]
    public void Half_typed_code_is_still_told_apart(string broken) => Assert.NotEqual(CodeText.Hash("var a = 1;"), CodeText.Hash(broken));
}
