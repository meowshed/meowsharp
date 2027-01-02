// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using MeowSharp.Setup;

namespace MeowSharp.Tests;

public sealed class JsonTextTests
{
    [Theory]
    [InlineData("""{"a":{"x":1}}""", """{"a":{}}""")]
    [InlineData("""{"a":{"x":{"y":[1,{}]},"b":2}}""", """{"a":{"b":2}}""")]
    [InlineData("""{"a":{"b":2,"x":1}}""", """{"a":{"b":2}}""")]
    [InlineData("""{"x":1,"a":{"x":1}}""", """{"x":1,"a":{}}""")]
    [InlineData("""{"b":{"x":1}}""", """{"b":{"x":1}}""")]
    [InlineData("""{"a":1}""", """{"a":1}""")]
    [InlineData("{\n  \"a\": {\n    \"b\": 2,\n    \"x\": 1\n  }\n}\n", "{\n  \"a\": {\n    \"b\": 2\n  }\n}\n")]
    [InlineData("{\r\n  \"a\": {\r\n    \"x\": 1,\r\n    \"b\": 2\r\n  }\r\n}", "{\r\n  \"a\": {\r\n    \"b\": 2\r\n  }\r\n}")]
    [InlineData("{\"a\": {\n  // mine\n  \"x\": 1, \"b\": 2\n}}", "{\"a\": {\n  // mine\n   \"b\": 2\n}}")]
    [InlineData("{\"a\": {\n  // mine\n  \"x\": 1 // of x\n}}", "{\"a\": {\n  // mine\n   // of x\n}}")]
    [InlineData("{\"a\": {\n  // mine\n  \"x\": 1 }}", "{\"a\": {\n  // mine\n   }}")]
    [InlineData("\uFEFF{\"a\":{\"x\":1}}", "\uFEFF{\"a\":{}}")]
    public void Only_the_property_is_removed(string text, string expected)
    {
        var rest = JsonText.Remove(text, ["a", "x"]);

        Assert.Equal(expected, rest);
        JsonText.Get(rest);
    }

    [Fact]
    public void What_is_not_an_object_is_not_found()
    {
        Assert.Null(JsonText.Get("""{"a":[1]}""", "a", "b"));
        Assert.Null(JsonText.Get("""{"a":"text"}""", "a"));
        Assert.Null(JsonText.Get("[]", "a"));
        Assert.Throws<IOException>(() => JsonText.Get("""{"a":{},"a":{}}""", "a"));
        Assert.Throws<IOException>(() => JsonText.Get("{"));
    }
}
