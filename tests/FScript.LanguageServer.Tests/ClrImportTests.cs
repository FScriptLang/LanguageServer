#if CLR_IMPORTS
using System.Text.Json.Nodes;
using FScript.Cli.Tests.Fixtures.Valid;
using NUnit.Framework;

namespace FScript.LanguageServer.Tests;

public sealed class ClrImportTests
{
    private LspClient.Client client = null!;
    private NuGetFixture fixture = null!;
    private string uri = "";
    private int id = 100;

    [SetUp]
    public void Start()
    {
        fixture = new NuGetFixture();
        client = LspClient.Start();
        uri = new Uri(Path.Combine(fixture.Directory,"main.fss")).AbsoluteUri;
    }

    [TearDown]
    public void Stop()
    {
        LspClient.Stop(client);
        ((IDisposable)fixture).Dispose();
    }

    private JsonArray Open(string source, string? target = null)
    {
        LspClient.SendNotification(client, "textDocument/didOpen", new JsonObject { ["textDocument"] = new JsonObject {
            ["uri"]=target ?? uri, ["languageId"]="fscript", ["version"]=1, ["text"]=source
        }});
        return Diagnostics(target ?? uri);
    }

    private JsonArray Diagnostics(string target) =>
        LspClient.ReadUntil(client, 10000, m => m["method"]?.ToString()=="textDocument/publishDiagnostics" &&
            m["params"]?["uri"]?.ToString()==target)["params"]!["diagnostics"]!.AsArray();

    private JsonNode Request(string method, int line, int character)
    {
        var p = new JsonObject {
            ["textDocument"]=new JsonObject { ["uri"]=uri },
            ["position"]=new JsonObject { ["line"]=line, ["character"]=character }
        };
        if (method=="rename") p["newName"]="Disk";
        if (method=="references") p["context"]=new JsonObject { ["includeDeclaration"]=true };
        LspClient.SendRequest(client, ++id, "textDocument/"+method, p);
        var response = LspClient.ReadUntil(client, 10000, m=>m["id"]?.ToString()==id.ToString());
        Assert.That(response["result"], Is.Not.Null, response.ToJsonString());
        return response["result"]!;
    }

    private string[] Labels(int line, int column) =>
        Request("completion",line,column)["items"]!.AsArray().Select(i => i!["label"]!.ToString()).ToArray();

    [Test]
    public void Nested_paths_and_optional_arguments_preserve_bindings()
    {
        LspTestFixture.Initialize(client);
        var errors = Open("""
            type Buyer = { Email: string }
            type Request = { Buyer: Buyer }
            let contact (r: {| Buyer.Email: string |}) = r.Buyer.Email
            let render (r: Request) (label: string = "to") =
                match r with
                | { Buyer.Email = address } -> $"{label} {address}"
            let original: Request = { Buyer = { Email = "old" } }
            let fixed = { original with Buyer.Email = "new" }
            let message = render fixed (label: "for")
            let other (label: string = "other") = label
            (message, contact fixed, render original, other (label: "untouched"))
            """);
        Assert.That(errors, Is.Empty, errors.ToJsonString());
        Assert.That(Request("hover", 10, 3).ToJsonString(), Does.Contain("string"));
        Assert.That(Request("definition", 5, 48)["range"]!["start"]!["line"]!.GetValue<int>(), Is.EqualTo(5));
        Assert.That(Request("references", 3, 26).AsArray(), Has.Count.EqualTo(3));
        Assert.That(Request("definition", 8, 29)["range"]!["start"]!["line"]!.GetValue<int>(), Is.EqualTo(3));
        Assert.That(Request("hover", 8, 29).ToJsonString(), Does.Contain("label : string"));
        var edits = Request("rename", 8, 29)["changes"]![uri]!.AsArray();
        Assert.That(edits.Select(e => e!["range"]!["start"]!["line"]!.GetValue<int>()), Is.EquivalentTo(new[] {3,5,8}));
        foreach (var edit in edits)
        {
            var range = edit!["range"]!;
            Assert.That(range["end"]!["character"]!.GetValue<int>() - range["start"]!["character"]!.GetValue<int>(), Is.EqualTo(5));
        }
    }

    [Test]
    public void Reader_exposes_explicit_cleanup_and_use_is_an_identifier()
    {
        LspTestFixture.Initialize(client);
        var errors = Open("""
            import dotnet::System.IO as IO
            let first text =
                let reader = IO.StringReader text
                let result = reader.ReadLine()
                reader.Dispose()
                result
            let use = first "hello"
            use
            """);
        Assert.That(errors, Is.Empty, errors.ToJsonString());
        Assert.That(Labels(4, 11), Does.Contain("ReadLine").And.Contain("Dispose"));
        Assert.That(Request("hover", 7, 2).ToJsonString(), Does.Contain("string option"));
    }

    [Test]
    public void Constant_patterns_require_literal_operands()
    {
        LspTestFixture.Initialize(client);
        var errors = Open("let answer n = match n with | 21 + 21 -> true | _ -> false");
        Assert.That(errors, Is.Empty, errors.ToJsonString());
        var invalid = new Uri(Path.Combine(fixture.Directory, "invalid.fss")).AbsoluteUri;
        var diagnostics = Open("let f x = match x with | 1 + x -> true | _ -> false", invalid);
        Assert.That(diagnostics.ToJsonString(), Does.Contain("literal constants"));
    }

    [Test]
    public void Flag_patterns_are_constants_and_preserve_local_bindings()
    {
        LspTestFixture.Initialize(client);
        var errors = Open("""
            import dotnet::System.Text.RegularExpressions as Rx
            let classify flags =
                match flags with
                | Rx.RegexOptions.IgnoreCase ||| Rx.RegexOptions.Multiline -> "both"
                | _ -> "other"
            let result = classify Rx.RegexOptions.None
            result
            """);
        Assert.That(errors, Is.Empty, errors.ToJsonString());
        Assert.That(Request("hover", 6, 2).ToJsonString(), Does.Contain("string"));
    }

    [Test]
    public void Nested_collection_inference_is_visible_in_hover()
    {
        LspTestFixture.Initialize(client);
        var errors = Open("import dotnet::System.Linq as Linq\nlet rows = Linq.Enumerable.Chunk [3;1;2] 2\nlet flat = Linq.Enumerable.SelectMany rows (fun row -> row)\n(rows,flat)");
        Assert.That(errors, Is.Empty, errors.ToJsonString());
        Assert.That(Request("hover",3,2).ToJsonString(), Does.Contain("int list list"));
        Assert.That(Request("hover",3,7).ToJsonString(), Does.Contain("int list"));
    }

    [Test]
    public void Framework_imports_use_script_signatures_and_file_local_aliases()
    {
        LspTestFixture.Initialize(client);
        var errors = Open("import dotnet::System.IO as IO\nlet lines = IO.File.ReadAllLines \"IO.File\"\n// IO.File\nlines\n");
        Assert.That(errors,Is.Empty,errors.ToJsonString());
        Assert.That(Labels(0,15), Does.Contain("System.IO"));
        Assert.That(Labels(1,15), Does.Contain("File"));
        Assert.That(Labels(1,20), Does.Contain("ReadAllLines"));
        Assert.That(Request("hover",1,22).ToJsonString(), Does.Contain("string list"));
        Assert.That(Request("signatureHelp",1,33)["signatures"]!.AsArray().Count,Is.GreaterThanOrEqualTo(1));
        Assert.That(Request("definition",1,13)["range"]!["start"]!["line"]!.GetValue<int>(),Is.Zero);
        Assert.That(Request("references",1,13).AsArray(),Has.Count.EqualTo(2));
        var edits = Request("rename",1,13)["changes"]![uri]!.AsArray();
        Assert.That(edits,Has.Count.EqualTo(2));
        Assert.That(edits[1]!["range"]!["end"]!["character"]!.GetValue<int>(), Is.EqualTo(14));
    }

    [Test]
    public void Closed_generics_show_constructor_and_indexer_signatures()
    {
        LspTestFixture.Initialize(client);
        var errors = Open("import dotnet::System as S\nimport dotnet::System.Text.Json as J\nlet cell = S.Lazy<int> 42\nlet root = (J.JsonDocument.Parse \"[42]\").RootElement\n(cell.Value,root[0].GetInt32())");
        Assert.That(errors,Is.Empty,errors.ToJsonString());
        Assert.That(Request("hover",2,14).ToJsonString(), Does.Contain("Lazy").And.Contain("int"));
        Assert.That(Request("signatureHelp",2,23).ToJsonString(), Does.Contain("value"));
        Assert.That(Request("hover",4,16).ToJsonString(), Does.Contain("JsonElement"));
        Assert.That(Request("signatureHelp",4,17).ToJsonString(), Does.Contain("JsonElement"));
    }

    [Test]
    public void Incomplete_indexer_keeps_signature_help()
    {
        LspTestFixture.Initialize(client);
        Open("import dotnet::System.Text.Json as J\nlet root = (J.JsonDocument.Parse \"[42]\").RootElement\nroot[");
        Assert.That(Request("signatureHelp",2,5).ToJsonString(), Does.Contain("JsonElement"));
    }

    [TestCase("import dotnet::System as S\nS.La", "Lazy")]
    [TestCase("import dotnet::System as S\nlet cell = S.Lazy<int> 42\ncell.", "Value")]
    [TestCase("import dotnet::System.Collections.Generic as G\nG.Comparer<int>.", "Default")]
    [TestCase("import dotnet::System.Text.Json as J\nlet root = (J.JsonDocument.Parse \"[42]\").RootElement\nroot[0].", "GetInt32")]
    [TestCase("import dotnet::System.IO as IO\nlet f = IO.FileInfo \"x\"\nf.", "Length")]
    [TestCase("import dotnet::System as S\nlet f = \"abc\"\nf.ToU", "ToUpperInvariant")]
    [TestCase("import dotnet::System.IO as IO\nIO.FileMode.", "Open")]
    [TestCase("import dotnet::System.IO as IO\nIO.File.ReadAllLines (", "path")]
    [TestCase("import dotnet::System.Text.Json as J\nJ.JsonDocument.Parse (", "options")]
    public void Completion_survives_incomplete_edits(string source,string expected)
    {
        LspTestFixture.Initialize(client);
        Open(source);
        var lines=source.Split('\n');
        Assert.That(Labels(lines.Length-1,lines[^1].Length), Does.Contain(expected));
    }

    [Test]
    public void Named_arguments_exclude_supplied_inputs_and_show_optional_parameters()
    {
        LspTestFixture.Initialize(client);
        const string last="J.JsonDocument.Parse (json: \"{}\") (";
        Open("import dotnet::System.Text.Json as J\n"+last);
        var items = Request("completion",1,last.Length)["items"]!.AsArray();
        var names = items.Select(item => item!["label"]!.ToString()).ToArray();
        Assert.That(items.Single(item => item!["label"]!.ToString() == "options")!["insertText"]!.ToString(), Is.EqualTo("options: "));
        Assert.That(names,Does.Contain("options").And.Not.Contain("json"));
        Assert.That(Request("signatureHelp",1,last.Length).ToJsonString(),Does.Contain("?options"));
    }

    [Test]
    public void Separate_named_arguments_keep_completion_and_signature_context()
    {
        LspTestFixture.Initialize(client);
        const string last = "    (x: 3.0)";
        Open("import dotnet::System as S\nS.Math.Pow\n    (y: 2.0)\n" + last);
        var names = Labels(3, last.IndexOf('x'));
        Assert.That(names, Does.Contain("x").And.Not.Contain("y"));
        var help = Request("signatureHelp", 3, last.Length - 1);
        Assert.That(help["activeParameter"]!.GetValue<int>(), Is.EqualTo(0));
        Assert.That(help.ToJsonString(), Does.Contain("Pow"));
    }

    [Test]
    public void Piped_input_is_not_suggested_again()
    {
        LspTestFixture.Initialize(client);
        const string last = "3.0 |> S.Math.Pow (";
        Open("import dotnet::System as S\n" + last);
        Assert.That(Labels(1, last.Length), Does.Contain("y").And.Not.Contain("x"));
    }

    [Test]
    public void Permission_restrictions_apply_to_diagnostics_and_suggestions()
    {
        fixture.WriteManifest("1.0.0");
        File.WriteAllText(fixture.ConfigPath,"[runtime]\npermissions=['Native']\n");
        LspTestFixture.InitializeWith(client,new JsonObject { ["configurationPath"]=fixture.ConfigPath, ["workspaceTrusted"]=true });
        var errors = Open("import dotnet::System.IO as IO\nIO.File.ReadAllTextAsync \"input\"");
        Assert.That(errors.ToJsonString(), Does.Contain("Threading"));
        Assert.That(Labels(1,8),Does.Contain("ReadAllText").And.Not.Contain("ReadAllTextAsync"));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Library_metadata_requires_trust_and_never_registers_providers(bool trusted)
    {
        fixture.AddProvider("1.0.0");
        fixture.WriteManifest("1.0.0");
        File.AppendAllText(fixture.ConfigPath,"mode='library'\n[runtime]\npermissions=['Native']\n");
        File.WriteAllText(Path.Combine(fixture.Directory,"provider-registration.requested"),"");
        LspTestFixture.InitializeWith(client,new JsonObject { ["configurationPath"]=fixture.ConfigPath,
            ["workspaceFolderUri"]=new Uri(fixture.Directory+Path.DirectorySeparatorChar).AbsoluteUri, ["workspaceTrusted"]=trusted });
        var errors = Open("import nuget::FScript.Cli.Tests.Fixtures.Valid as Lib\nlet n = Lib.NativeCounter 10\nn.Value |> ignore\nn.Dispose()\n");
        Assert.That(File.Exists(Path.Combine(fixture.Directory,"provider-registration.executed")), Is.False);
        Assert.That(Directory.Exists(Path.Combine(fixture.Directory,".fscript")), Is.EqualTo(trusted));
        if (!trusted) { Assert.That(errors,Is.Not.Empty); return; }
        Assert.That(errors,Is.Empty,errors.ToJsonString());
        Assert.That(Labels(1,12),Does.Contain("NativeCounter"));
        Assert.That(Labels(2,2),Does.Contain("Value").And.Contain("Dispose"));
        Assert.That(Request("hover",2,4).ToJsonString(),Does.Contain("int"));
        Assert.That(Request("hover",3,4).ToJsonString(),Does.Contain("IDisposable"));
    }

    [Test]
    public void Unsaved_dependency_reanalysis_uses_scoped_imports()
    {
        LspTestFixture.Initialize(client);
        var path = Path.Combine(fixture.Directory,"lib.fss");
        var child = new Uri(path).AbsoluteUri;
        File.WriteAllText(path, "let value = 42");
        Assert.That(Open("import \"lib.fss\" as Lib\nlet n: int = Lib.value\nn"),Is.Empty);
        var errors = Open("import dotnet::System.IO as IO\nlet value = IO.Path.GetFullPath \".\"",child);
        Assert.That(errors,Is.Empty,errors.ToJsonString());
        Assert.That(Diagnostics(uri),Is.Not.Empty);
        LspClient.SendNotification(client,"textDocument/didClose",new JsonObject { ["textDocument"]=new JsonObject { ["uri"]=child } });
        Assert.That(Diagnostics(uri),Is.Empty);
    }

    [Test]
    public void Unknown_members_and_missing_packages_report_engine_diagnostics()
    {
        LspTestFixture.Initialize(client);
        Assert.That(Open("import dotnet::System.NotARealNamespace as Missing\n42").ToJsonString(), Does.Contain("Unknown .NET namespace"));
        Assert.That(Open("import dotnet::System.IO as IO\nIO.File.NoSuchApi()").ToJsonString(),Does.Contain("NoSuchApi"));
        Assert.That(Open("import nuget::NodaTime as Time\n42").ToJsonString(),Does.Contain("library"));
    }
}
#endif
