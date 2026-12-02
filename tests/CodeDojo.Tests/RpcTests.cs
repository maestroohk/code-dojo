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
}
