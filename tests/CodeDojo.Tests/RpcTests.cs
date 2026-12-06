using System.Text.Json.Nodes;
using CodeDojo;

namespace CodeDojo.Tests;

/// <summary>gRPC and GraphQL for learner code (CSharpRunner.Rpc.cs) and the rpc visuals (RpcViz.cs). They run real programs.</summary>
public class RpcTests
{
    static readonly CSharpRunner Runner = new();
    static readonly Checker Checker = new(Runner);

    /// <summary>A step as the content loader serves it: multi-line fields joined into one string.</summary>
    static JsonObject Step(string json)
    {
        var step = JsonNode.Parse(json)!.AsObject();
        foreach (var key in new[] { "template", "solution", "starter" })
            if (step[key] is JsonArray lines) step[key] = string.Join("\n", lines.Select(l => (string?)l));
        return step;
    }
    static string Why(CheckResult r) => string.Join("\n", r.Tests.Select(t => $"{t.Name}: {t.Detail}")) + "\n" + r.Stdout + "\n" + r.Stderr
        + string.Join("\n", r.Diagnostics.Select(d => $"{d.File}:{d.Line} {d.Message}"));

    [Fact]
    public async Task A_console_program_runs_with_the_rpc_libraries()
    {
        var (program, diags) = Runner.Compile("Console.WriteLine(new Google.Protobuf.WellKnownTypes.Duration { Seconds = 3 }.ToString());", rpc: "grpc");
        Assert.True(program is not null, string.Join("\n", diags.Select(d => d.Message)));
        using (program)
        {
            var run = await Runner.Run(program!, null);
            Assert.True(run.ExitCode == 0, run.Stdout + run.Stderr);
            Assert.Equal("\"3s\"", run.Stdout.Trim());
        }
    }

    [Fact]
    public async Task A_graphql_server_answers_a_posted_query()
    {
        var step = Step("""
            { "type": "code", "framework": "web+graphql",
              "template": ["{{CODE}}", "static class DojoTests { public static async Task Run(HttpClient http) {",
                "  var j = await DojoGraphQL.Post(http, \"{ book(id: 3) { id title } }\");",
                "  Dojo.Eq(\"title\", \"Dune\", DojoGraphQL.At(j, \"data.book.title\"));", "}}"] }
            """);
        var code = """
            var builder = WebApplication.CreateBuilder(args);
            builder.Services.AddGraphQLServer().AddQueryType<Query>();
            var app = builder.Build();
            app.MapGraphQL();
            app.Run();
            public class Query { public Book GetBook(int id) => new Book(id, "Dune"); }
            public record Book(int Id, string Title);
            """;
        var r = await Checker.Check(step, code);
        Assert.True(r.Passed, Why(r));
    }

    [Fact]
    public async Task A_grpc_service_is_called_over_http2_with_code_generated_by_protoc()
    {
        var step = Step("""
            { "type": "code", "framework": "web+grpc",
              "proto": ["syntax = \"proto3\";", "option csharp_namespace = \"Shop\";", "package shop.v1;",
                "service Prices { rpc GetPrice (PriceRequest) returns (PriceReply); }",
                "message PriceRequest { string sku = 1; }", "message PriceReply { string sku = 1; int64 cents = 2; }"],
              "template": ["{{CODE}}", "static class DojoTests { public static async Task Run(HttpClient http) {",
                "  using var ch = DojoGrpc.Channel(http); var client = new Shop.Prices.PricesClient(ch);",
                "  var r = await client.GetPriceAsync(new Shop.PriceRequest { Sku = \"A1\" }, deadline: DateTime.UtcNow.AddSeconds(5));",
                "  Dojo.Eq(\"cents\", 1999L, r.Cents);",
                "  await DojoGrpc.Status(\"empty sku\", StatusCode.InvalidArgument, async () => await client.GetPriceAsync(new Shop.PriceRequest(), deadline: DateTime.UtcNow.AddSeconds(5)));", "}}"] }
            """);
        var code = """
            using Shop;
            var builder = WebApplication.CreateBuilder(args);
            builder.Services.AddGrpc();
            var app = builder.Build();
            app.MapGrpcService<PriceService>();
            app.Run();
            class PriceService : Prices.PricesBase
            {
                public override Task<PriceReply> GetPrice(PriceRequest r, ServerCallContext c) =>
                    r.Sku == "" ? throw new RpcException(new Status(StatusCode.InvalidArgument, "sku is required"))
                                : Task.FromResult(new PriceReply { Sku = r.Sku, Cents = 1999 });
            }
            """;
        var r = await Checker.Check(step, code);
        Assert.True(r.Passed, Why(r));
    }

    [Fact]
    public async Task A_broken_proto_reports_protoc_errors_on_its_own_lines()
    {
        var step = Step("""{ "type": "code", "framework": "grpc", "proto": ["syntax = \"proto3\";", "message A { string x = 1; int32 y = 1; }"] }""");
        var r = await Checker.Check(step, "Console.WriteLine(1);");
        Assert.False(r.Compiled);
        var d = Assert.Single(r.Diagnostics);
        Assert.True(d.File == "service.proto", d.File + " | " + d.Message);
        Assert.Equal("service.proto", d.File);
        Assert.Equal(2, d.Line);
        Assert.Contains("has already been used", d.Message);
    }

    [Fact]
    public async Task The_wire_card_encodes_like_generated_code_and_decodes_every_byte()
    {
        var r = await RpcViz.Run(Runner, Step($$"""
            { "kind": "wire", "type": "Order",
              "proto": ["syntax = \"proto3\";", "package shop.v1;",
                "message Order { int32 id = 1; string customer = 2; repeated int32 qty = 3; sint32 delta = 4; Line line = 5; bool gift = 6; }",
                "message Line { string sku = 1; }"],
              "json": { "id": 150, "customer": "Ada", "qty": [1, 2, 300], "delta": -2, "line": { "sku": "A-1" }, "gift": false } }
            """));
        Assert.Null((string?)r["error"]);
        Assert.Equal("08960112034164611A040102AC0220032A050A03412D31", (string?)r["hex"]);
        var segs = r["segments"]!.AsArray();
        Assert.Contains(segs, s => (string?)s!["role"] == "varint" && (string?)s["value"] == "150");
        Assert.Contains(segs, s => (string?)s!["role"] == "varint" && (string?)s["value"] == "-2");
        Assert.Contains(segs, s => (string?)s!["role"] == "string" && (string?)s["value"] == "\"A-1\"");
        // Timestamp is generated code in Google.Protobuf: its own serializer is the reference.
        var ts = await RpcViz.Run(Runner, Step("""
            { "kind": "wire", "type": "google.protobuf.Timestamp", "proto": ["syntax = \"proto3\";", "import \"google/protobuf/timestamp.proto\";"],
              "json": { "seconds": 1700000000, "nanos": 5 } }
            """));
        Assert.Equal(Convert.ToHexString(Google.Protobuf.MessageExtensions.ToByteArray(new Google.Protobuf.WellKnownTypes.Timestamp { Seconds = 1700000000, Nanos = 5 })), (string?)ts["hex"]);
    }

    [Fact]
    public async Task Reading_new_bytes_with_an_old_schema_keeps_the_new_field_as_unknown()
    {
        var r = await RpcViz.Run(Runner, Step("""
            { "kind": "wire", "type": "Order",
              "proto": ["syntax = \"proto3\";", "message Order { int32 id = 1; string coupon = 7; }"],
              "json": { "id": 1, "coupon": "SPRING" },
              "readAs": { "proto": ["syntax = \"proto3\";", "message Order { int32 id = 1; }"], "label": "v1" } }
            """));
        Assert.Null((string?)r["error"]);
        var old = r["readAs"]!["segments"]!.AsArray();
        Assert.Contains(old, s => (bool?)s!["unknown"] == true && (int?)s["field"] == 7);
    }

    [Fact]
    public async Task The_timeline_runs_a_real_server_streaming_call_and_a_deadline_ends_it()
    {
        var ok = await RpcViz.Run(Runner, Step("""{ "kind": "timeline", "mode": "server", "messages": 3, "serverDelayMs": 20 }"""));
        Assert.True((string?)ok["error"] is null, (string?)ok["error"]);
        Assert.Equal("OK", (string?)ok["status"]);
        Assert.Equal(3, ok["events"]!.AsArray().Count(e => (string?)e!["side"] == "client" && (string?)e["kind"] == "recv"));
        var late = await RpcViz.Run(Runner, Step("""{ "kind": "timeline", "mode": "unary", "serverDelayMs": 1500, "deadlineMs": 200 }"""));
        Assert.Equal("DeadlineExceeded", (string?)late["status"]);
        Assert.Contains(late["events"]!.AsArray(), e => (string?)e!["side"] == "server" && (string?)e["kind"] == "cancel");
    }

    [Fact]
    public async Task The_resolver_card_shows_n_plus_one_and_the_dataloader_fix()
    {
        const string q = """{ "kind": "resolvers", "query": "{ authors(first: 3) { name books { title reviews { stars } } } }", "mode": "MODE" }""";
        var naive = await RpcViz.Run(Runner, Step(q.Replace("MODE", "naive")));
        Assert.True((string?)naive["error"] is null, (string?)naive["error"]);
        Assert.Null(naive["result"]!["errors"]);
        Assert.Equal(1 + 3 + 9, naive["sql"]!.AsArray().Count);
        var batched = await RpcViz.Run(Runner, Step(q.Replace("MODE", "dataloader")));
        Assert.Equal(3, batched["sql"]!.AsArray().Count);
        Assert.Equal(naive["result"]!.ToJsonString(), batched["result"]!.ToJsonString());
    }
}
