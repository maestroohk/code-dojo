using System.Text.Json.Nodes;
using CodeDojo;

namespace CodeDojo.Tests;

public class ArchVizTests
{
    static readonly CSharpRunner Runner = new();

    const string Clean = """
        // File: Shop.Domain/Order.cs
        namespace Shop.Domain
        {
            public interface IOrderRepository { Order? Find(int id); void Add(Order order); }
            public class Order { public int Id { get; private set; } public decimal Total { get; private set; } }
        }
        // File: Shop.Application/PlaceOrder.cs
        namespace Shop.Application
        {
            using Shop.Domain;
            public class PlaceOrderHandler(IOrderRepository orders) { public void Handle() => orders.Add(new Order()); }
        }
        // File: Shop.Infrastructure/Repo.cs
        namespace Shop.Infrastructure
        {
            using Shop.Domain;
            public class InMemoryOrders : IOrderRepository
            {
                readonly List<Order> _all = [];
                public Order? Find(int id) => _all.FirstOrDefault(o => o.Id == id);
                public void Add(Order order) => _all.Add(order);
            }
        }
        """;

    static ArchGraph.Response Run(string code, ArchGraph.Request? req = null) =>
        ArchGraph.Analyze(Runner.IntelReferences, (req ?? new(null, null, null, null, null)) with { Code = JsonValue.Create(code) });

    [Fact]
    public void Splits_files_and_puts_types_in_layers()
    {
        var r = Run(Clean);
        Assert.Null(r.Error);
        Assert.Empty(r.Diagnostics);
        Assert.Equal(["Shop.Domain/Order.cs", "Shop.Application/PlaceOrder.cs", "Shop.Infrastructure/Repo.cs"], r.Files.Select(f => f.Path));
        Assert.Equal("Domain", r.Nodes.Single(n => n.Name == "Order").Layer);
        Assert.Equal("Infrastructure", r.Nodes.Single(n => n.Name == "InMemoryOrders").Layer);
        Assert.Equal("interface", r.Nodes.Single(n => n.Name == "IOrderRepository").Kind);
        var impl = r.Edges.Single(e => e.From == "Shop.Infrastructure.InMemoryOrders" && e.To == "Shop.Domain.IOrderRepository");
        Assert.Equal("inherits", impl.Kind);
        Assert.Equal(0, r.Violations);
        Assert.Empty(r.Cycles);
    }

    [Fact]
    public void Domain_using_infrastructure_or_ef_core_is_a_violation_with_its_line()
    {
        var mud = Clean.Replace("public class Order {", "[System.ComponentModel.DataAnnotations.Schema.Table(\"orders\")] public class Order { public Shop.Infrastructure.InMemoryOrders? Repo; ");
        var r = Run(mud);
        Assert.Empty(r.Diagnostics);
        var bad = r.Edges.Where(e => e.Violation).ToList();
        Assert.Equal(2, bad.Count);
        Assert.Contains(bad, e => e.To == "fw:DataAnnotations" && e.Kind == "attribute" && e.Line == 4);
        Assert.Contains(bad, e => e.To == "Shop.Infrastructure.InMemoryOrders" && e.Why!.Contains("Domain must not depend on Infrastructure"));
        Assert.Contains("Domain ⇄ Infrastructure", r.Cycles.Select(c => c.Replace("Infrastructure ⇄ Domain", "Domain ⇄ Infrastructure")));
    }

    [Fact]
    public void Extension_methods_count_as_framework_use()
    {
        var code = """
            namespace Shop.Application
            {
                using Microsoft.EntityFrameworkCore;
                public class Report { public int Count(IQueryable<string> q) => q.AsNoTracking().Count(); }
            }
            """;
        var r = Run(code);
        Assert.Empty(r.Diagnostics);
        Assert.Contains(r.Edges, e => e.To == "fw:EF Core" && e.Kind == "calls" && e.Violation);
    }

    [Fact]
    public void A_map_groups_namespaces_into_contexts_with_their_own_rules()
    {
        var code = """
            namespace Shop.Sales { public class Order { public Shop.Billing.Invoice? Invoice; } }
            namespace Shop.Billing { public class Invoice { } }
            """;
        var r = Run(code, new(null, null, ["Sales", "Billing"], new() { ["Sales"] = [], ["Billing"] = [] },
            new() { ["Shop.Sales"] = "Sales", ["Shop.Billing"] = "Billing" }));
        Assert.Equal("Sales", r.Nodes.Single(n => n.Name == "Order").Layer);
        Assert.Single(r.Edges, e => e.Violation);
    }

    [Fact]
    public void Validate_checks_expected_violations()
    {
        var step = JsonNode.Parse("""{ "type": "learn", "body": "x", "archgraph": { "code": "namespace A.Domain { public class X { } }", "expect": 1 } }""")!.AsObject();
        Assert.Contains(ArchGraph.Check(Runner, step), m => m.Contains("\"expect\" says 1"));
    }

    [Fact]
    public void DddViz_catches_bad_relations_and_invariants()
    {
        var map = JsonNode.Parse("""{ "type": "learn", "body": "x", "dddviz": { "kind": "contextmap", "contexts": [ { "id": "a", "name": "A" }, { "id": "b", "name": "B" } ], "relations": [ { "up": "a", "down": "c" } ] } }""")!.AsObject();
        Assert.Contains(DddViz.Check(map), m => m.Contains("must be context ids"));
        var agg = JsonNode.Parse("""{ "type": "learn", "body": "x", "dddviz": { "kind": "aggregate", "root": { "name": "Order", "fields": ["Status"] }, "invariants": [ { "text": "t", "touches": ["Lines"] } ] } }""")!.AsObject();
        Assert.Contains(DddViz.Check(agg), m => m.Contains("touches \"Lines\""));
    }
}
