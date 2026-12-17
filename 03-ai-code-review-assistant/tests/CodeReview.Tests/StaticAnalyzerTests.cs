using CodeReview.Api.Analysis;

namespace CodeReview.Tests;

public class StaticAnalyzerTests
{
    private static IReadOnlyList<string> Rules(string code) =>
        new StaticAnalyzer().Analyze(code).Issues.Select(i => i.RuleId).ToList();

    private static string Wrap(string members) => $$"""
        using System;
        using System.Threading.Tasks;
        public class Sample
        {
        {{members}}
        }
        """;

    [Fact]
    public void Detects_async_void_but_allows_event_handlers()
    {
        Assert.Contains("CR001", Rules(Wrap("public async void Run() { await Task.Delay(1); }")));
        Assert.DoesNotContain("CR001", Rules(Wrap("private async void OnClick(object sender, EventArgs e) { await Task.Delay(1); }")));
    }

    [Theory]
    [InlineData("public int M() => GetAsync().Result;")]
    [InlineData("public void M() { DoAsync().Wait(); }")]
    [InlineData("public int M() => GetAsync().GetAwaiter().GetResult();")]
    public void Detects_sync_over_async(string member)
    {
        Assert.Contains("CR002", Rules(Wrap(member)));
    }

    [Fact]
    public void Ignores_Result_properties_that_are_not_tasks()
    {
        Assert.DoesNotContain("CR002", Rules(Wrap("public object M(Response r) => r.Result;")));
    }

    [Fact]
    public void Detects_empty_catch_and_throw_ex()
    {
        var rules = Rules(Wrap("""
            public void A() { try { } catch (Exception) { } }
            public void B() { try { } catch (Exception ex) { throw ex; } }
            """));

        Assert.Contains("CR003", rules);
        Assert.Contains("CR004", rules);
    }

    [Fact]
    public void Plain_rethrow_is_fine()
    {
        Assert.DoesNotContain("CR004", Rules(Wrap("public void B() { try { } catch (Exception ex) { Console.WriteLine(ex); throw; } }")));
    }

    [Fact]
    public void Detects_string_concatenation_in_loops_only()
    {
        Assert.Contains("CR007", Rules(Wrap("public string M(string[] xs) { var s = \"\"; foreach (var x in xs) { s += x + \",\"; } return s; }")));
        Assert.DoesNotContain("CR007", Rules(Wrap("public string M(string x) { var s = \"a\"; s += x + \",\"; return s; }")));
    }

    [Fact]
    public void Detects_public_mutable_fields_but_not_constants_or_readonly()
    {
        var rules = new StaticAnalyzer().Analyze(Wrap("""
            public string Name;
            public const int Max = 3;
            public static readonly int Min = 1;
            """)).Issues;

        var issue = Assert.Single(rules, i => i.RuleId == "CR009");
        Assert.Contains("Name", issue.Message);
    }

    [Fact]
    public void Detects_new_HttpClient_and_DateTime_Now()
    {
        var rules = Rules(Wrap("public object M() { var c = new System.Net.Http.HttpClient(); return DateTime.Now; }"));

        Assert.Contains("CR010", rules);
        Assert.Contains("CR011", rules);
    }

    [Theory]
    [InlineData("public string Q(string id) => \"SELECT * FROM Users WHERE Id = '\" + id + \"'\";")]
    [InlineData("public string Q(string id) => $\"DELETE FROM Users WHERE Id = {id}\";")]
    public void Detects_sql_injection_risks(string member)
    {
        Assert.Contains("CR012", Rules(Wrap(member)));
    }

    [Fact]
    public void Parameterised_sql_is_not_flagged()
    {
        Assert.DoesNotContain("CR012", Rules(Wrap("public string Q() => \"SELECT * FROM Users WHERE Id = @id\";")));
    }

    [Fact]
    public void Detects_long_methods_many_parameters_and_deep_nesting()
    {
        var longBody = string.Join("\n", Enumerable.Range(0, 70).Select(i => $"var v{i} = {i};"));
        var options = new StaticAnalysisOptions { MaxMethodLines = 60, MaxParameters = 5, MaxNestingDepth = 3 };
        var analyzer = new StaticAnalyzer(options);

        var issues = analyzer.Analyze(Wrap($$"""
            public void Long() {
            {{longBody}}
            }
            public void Many(int a, int b, int c, int d, int e, int f) { }
            public void Deep(int x) { if (x > 0) { for (var i = 0; i < x; i++) { while (x > 1) { if (x > 2) { x--; } } } } }
            """)).Issues.Select(i => i.RuleId).ToList();

        Assert.Contains("CR005", issues);
        Assert.Contains("CR006", issues);
        Assert.Contains("CR008", issues);
    }

    [Fact]
    public void Else_if_chains_do_not_count_as_nesting()
    {
        var analyzer = new StaticAnalyzer(new StaticAnalysisOptions { MaxNestingDepth = 2 });

        var issues = analyzer.Analyze(Wrap(
            "public int M(int x) { if (x == 1) return 1; else if (x == 2) return 2; else if (x == 3) return 3; else if (x == 4) return 4; return 0; }")).Issues;

        Assert.DoesNotContain(issues, i => i.RuleId == "CR008");
    }

    [Fact]
    public void Reports_syntax_errors_with_compiler_ids()
    {
        var result = new StaticAnalyzer().Analyze("public class Broken { void M() { var x = ; } }");

        Assert.True(result.HasSyntaxErrors);
        Assert.Contains(result.Issues, i => i.RuleId.StartsWith("CS", StringComparison.Ordinal));
    }

    [Fact]
    public void Sample_legacy_service_triggers_the_expected_rules()
    {
        var code = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "LegacyOrderService.cs"));

        var rules = new StaticAnalyzer().Analyze(code, "LegacyOrderService.cs").Issues.Select(i => i.RuleId).ToHashSet();

        foreach (var expected in new[] { "CR001", "CR002", "CR003", "CR004", "CR007", "CR009", "CR010", "CR011", "CR012" })
        {
            Assert.Contains(expected, rules);
        }
    }

    [Fact]
    public void Metrics_count_types_and_methods()
    {
        var result = new StaticAnalyzer().Analyze(Wrap("public void A() { } public void B() { }"));

        Assert.Equal(1, result.Metrics.Types);
        Assert.Equal(2, result.Metrics.Methods);
    }
}
