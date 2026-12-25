using System.Text.Json.Nodes;
using NUnit.Framework;

namespace FScript.LanguageServer.Tests;

[TestFixture]
public sealed class ExportAttributeTests
{
    private static void WithDocument(string source, Action<LspClient.Client, string, JsonNode> test)
    {
        var client = LspClient.StartCSharp();
        var path = Path.Combine(Path.GetTempPath(), $"exports-{Guid.NewGuid():N}.fss");
        File.WriteAllText(path, source);
        var uri = new Uri(path).AbsoluteUri;
        try
        {
            LspTestFixture.Initialize(client);
            LspClient.SendNotification(client, "textDocument/didOpen", new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = uri, ["languageId"] = "fscript", ["version"] = 1, ["text"] = source }
            });
            var diagnostics = LspClient.ReadUntil(client, 10_000, msg => msg["method"]?.GetValue<string>() == "textDocument/publishDiagnostics" && msg["params"]?["uri"]?.GetValue<string>() == uri);
            test(client, uri, diagnostics);
        }
        finally
        {
            try { LspTestFixture.Shutdown(client); } catch { }
            LspClient.Stop(client);
            File.Delete(path);
        }
    }

    private static JsonNode Request(LspClient.Client client, string uri, string method, int line, int character)
    {
        LspClient.SendRequest(client, 751, method, new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri },
            ["position"] = new JsonObject { ["line"] = line, ["character"] = character },
            ["context"] = new JsonObject { ["includeDeclaration"] = true }
        });
        return LspClient.ReadUntil(client, 10_000, msg => msg["id"] is JsonValue value && value.TryGetValue<int>(out var id) && id == 751);
    }

    [Test]
    public void Multiline_export_attributes_preserve_symbols_hover_and_constructor_references()
    {
        WithDocument("type Flag = Default | Dispatch\n[<export([Default])>]\nlet defaults (context: int) = context\ndefaults 42", (client, uri, diagnostics) =>
        {
            Assert.That(diagnostics["params"]?["diagnostics"]?.AsArray().Count, Is.Zero);
            var attributeHover = Request(client, uri, "textDocument/hover", 1, 4);
            Assert.That(attributeHover["result"]?["contents"]?["value"]?.GetValue<string>(), Does.Contain("static metadata"));
            var constructorHover = Request(client, uri, "textDocument/hover", 1, 12);
            Assert.That(constructorHover["result"]?["contents"]?["value"]?.GetValue<string>(), Does.Contain("Flag"));
            var references = Request(client, uri, "textDocument/references", 1, 12);
            Assert.That(references["result"]?.AsArray().Count, Is.GreaterThanOrEqualTo(2));
            var definition = Request(client, uri, "textDocument/definition", 1, 12);
            Assert.That(definition["result"], Is.Not.Null);
            var bodyHover = Request(client, uri, "textDocument/hover", 2, 31);
            Assert.That(bodyHover["result"]?["contents"]?["value"]?.GetValue<string>(), Does.Contain("int"));
        });
    }

    [Test]
    public void Incomplete_metadata_completion_preserves_constructors_and_omits_functions()
    {
        WithDocument("type Flag = Default | Dispatch\nlet Danger x = x\n[<export([D", (client, uri, _) =>
        {
            var completion = Request(client, uri, "textDocument/completion", 2, 11);
            var labels = completion["result"]?["items"]?.AsArray().Select(item => item?["label"]?.GetValue<string>()).ToArray();
            Assert.That(labels, Does.Contain("Default"));
            Assert.That(labels, Does.Contain("Dispatch"));
            Assert.That(labels, Does.Not.Contain("Danger"));
        });
    }

    [Test]
    public void Attribute_name_completion_offers_export()
    {
        WithDocument("[<ex", (client, uri, _) =>
        {
            var completion = Request(client, uri, "textDocument/completion", 0, 4);
            Assert.That(completion["result"]?["items"]?.AsArray().Select(item => item?["label"]?.GetValue<string>()), Does.Contain("export"));
        });
    }

    [TestCase("[<export([1; true])>]\nlet run x = x", "type")]
    [TestCase("[<export(getFlags ())>]\nlet run x = x", "parse")]
    public void Invalid_metadata_reports_editor_diagnostics(string source, string phase)
    {
        WithDocument(source, (_, _, diagnostics) =>
        {
            var items = diagnostics["params"]?["diagnostics"]?.AsArray();
            Assert.That(items?.Count, Is.GreaterThan(0));
            Assert.That(items?.Any(item => item?["source"]?.GetValue<string>()?.Contains(phase) == true || item?["code"]?.ToString().Contains(phase) == true), Is.True);
        });
    }

    [Test]
    public void Private_keyword_is_offered()
    {
        WithDocument("pri", (client, uri, _) =>
        {
            var items = Request(client, uri, "textDocument/completion", 0, 3)["result"]?["items"]?.AsArray();
            Assert.That(items?.Select(item => item?["label"]?.GetValue<string>()), Does.Contain("private"));
        });
    }

    [Test]
    public void Imported_completions_respect_module_visibility()
    {
        var supportsPrivacy = typeof(FScript.Language.TypeDef).GetProperty("PrivateFields") != null;
        var modifier = supportsPrivacy ? "private " : "";
        var file = $"people-{Guid.NewGuid():N}.fss";
        var path = Path.Combine(Path.GetTempPath(), file);
        var module = $"type {modifier}Status = | Active | Former\ntype Person =\n    {{ Name: string\n      {modifier}Age: int }}\nlet {modifier}age = 42\nlet create name = {{ Name = name; Age = age }}";
        var source = $"import \"{file}\" as People\nlet p = People.create \"Ada\"\n";
        try
        {
            File.WriteAllText(path, module);
            WithDocument(source + "p.Name", (client, uri, diagnostics) =>
            {
                Assert.That(diagnostics["params"]?["diagnostics"]?.AsArray(), Is.Empty, diagnostics.ToString());
                var items = Request(client, uri, "textDocument/completion", 1, 15)["result"]?["items"]?.AsArray();
                var labels = items?.Select(item => item?["label"]?.GetValue<string>()).ToArray();
                Assert.That(labels, Does.Contain("People.create"));
                foreach (var name in new[] { "People.age", "People.Status", "People.Status.Active" })
                    Assert.That(labels!.Contains(name), Is.EqualTo(!supportsPrivacy), name);
                var fields = Request(client, uri, "textDocument/completion", 2, 2)["result"]?["items"]?.AsArray();
                var names = fields?.Select(item => item?["label"]?.GetValue<string>()).ToArray();
                Assert.That(names, Does.Contain("Name"));
                Assert.That(names!.Contains("Age"), Is.EqualTo(!supportsPrivacy));
            });
            WithDocument(source + "p.", (client, uri, _) =>
            {
                var fields = Request(client, uri, "textDocument/completion", 2, 2)["result"]?["items"]?.AsArray();
                var names = fields?.Select(item => item?["label"]?.GetValue<string>()).ToArray();
                Assert.That(names, Does.Contain("Name"));
                Assert.That(names!.Contains("Age"), Is.EqualTo(!supportsPrivacy));
            });
            WithDocument(source + "p.Age", (_, _, diagnostics) =>
                Assert.That(diagnostics["params"]?["diagnostics"]?.AsArray().Count > 0, Is.EqualTo(supportsPrivacy)));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static bool SupportsExtensions =>
        typeof(FScript.Language.TypeDef).Assembly.GetType("FScript.Language.Ast")?.GetMethod("extensionName") != null;

    [Test]
    public void Extension_members_are_dot_only_and_resolve_to_the_selected_declaration()
    {
        const string source = "let scale (this x: int) k = x*k\nlet n = 2\nn.scale 3";
        WithDocument(source, (client, uri, diagnostics) =>
        {
            var errors = diagnostics["params"]!["diagnostics"]!.AsArray();
            if (!SupportsExtensions)
            {
                Assert.That(errors, Is.Not.Empty);
                return;
            }
            Assert.That(errors, Is.Empty, errors.ToString());
            var methods = Request(client, uri, "textDocument/completion", 2, 2)["result"]!["items"]!.AsArray();
            Assert.That(methods.Select(m => m!["label"]!.ToString()), Does.Contain("scale"));
            var ordinary = Request(client, uri, "textDocument/completion", 2, 0)["result"]!["items"]!.AsArray();
            Assert.That(ordinary.Select(m => m!["label"]!.ToString()), Does.Not.Contain("scale"));
            var hover = Request(client, uri, "textDocument/hover", 2, 4)["result"];
            Assert.That(hover!["contents"]!["value"]!.ToString(), Does.Contain("extension function"));
            var references = Request(client, uri, "textDocument/references", 2, 4)["result"]!.AsArray();
            Assert.That(references, Has.Count.EqualTo(2));
            var location = Request(client, uri, "textDocument/definition", 2, 4)["result"]!;
            Assert.That(location["range"]!["start"]!["line"]!.GetValue<int>(), Is.Zero);
        });
    }

    [Test]
    public void Extension_members_from_direct_imports_respect_privacy_and_overrides()
    {
        if (!SupportsExtensions)
            Assert.Ignore("The installed language engine predates extension declarations.");
        var file = $"members-{Guid.NewGuid():N}.fss";
        var path = Path.Combine(Path.GetTempPath(), file);
        try
        {
            File.WriteAllText(path, "let private hidden (this x: int) = x\nlet bump (this x: int) = x.hidden()+1");
            var source = $"import \"{file}\" as M\nlet n = 2\nlet first = n.bump()\nlet bump (this x: int) = x+2\nn.bump()";
            WithDocument(source, (client, uri, diagnostics) =>
            {
                Assert.That(diagnostics["params"]!["diagnostics"]!.AsArray(), Is.Empty, diagnostics.ToString());
                var completion = Request(client, uri, "textDocument/completion", 4, 2)["result"]!["items"]!.AsArray();
                var labels = completion.Select(m => m!["label"]!.ToString()).ToArray();
                Assert.That(labels, Does.Contain("bump"));
                Assert.That(labels, Does.Not.Contain("hidden"));
                var before = Request(client, uri, "textDocument/definition", 2, 15)["result"]!;
                Assert.That(before["uri"]!.ToString(), Does.EndWith(file));
                var after = Request(client, uri, "textDocument/definition", 4, 3)["result"]!;
                Assert.That(after["uri"]!.ToString(), Is.EqualTo(uri));
                Assert.That(after["range"]!["start"]!["line"]!.GetValue<int>(), Is.EqualTo(3));
            });
        }
        finally
        {
            File.Delete(path);
        }
    }
}
