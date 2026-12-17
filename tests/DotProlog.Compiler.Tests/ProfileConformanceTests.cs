using DotProlog.Runtime;

namespace DotProlog.Compiler.Tests;

/// <summary>Part 1 clause 5 checks for the boundary between the two language profiles.</summary>
public sealed class ProfileConformanceTests
{
    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void InitialOperatorsAndCharacterConversion(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        Assert.Single(engine.Query(@"current_prolog_flag(char_conversion,on), \+ current_char_conversion(_,_)").Solutions());
        ConformanceEvidence.Passed("profile", mode, "managed-vm", "identity_conversion");

        const string prefix =
            "dynamic discontiguous multifile ensure_loaded include initialization module use_module meta_predicate";
        foreach (var name in prefix.Split(' '))
            CheckOperator(name, 1150, "fx");
        CheckOperator("*->", 1050, "xfy");
        CheckOperator(":=", 990, "xfx");
        CheckOperator("xor", 500, "yfx");
        CheckOperator("rdiv", 400, "yfx");
        CheckOperator(".", 100, "yfx");
        CheckOperator("$", 1, "fx");
        ConformanceEvidence.Passed("profile", mode, "managed-vm", "initial_operators");

        void CheckOperator(string name, int priority, string specifier)
        {
            var expected = mode == PrologLanguageMode.StrictIso ? "[]" : $"[{priority}-{specifier}]";
            var goal = $"findall(P-S,current_op(P,S,'{name}'),Ops), Ops == {expected}";
            Assert.Single(engine.Query(goal).Solutions());
        }
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void RejectedOperatorsLeaveTheTableIntact(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        const string goal = """
            catch((op(200,xf,+), fail), error(permission_error(create,operator,+),_), true),
            current_op(500,yfx,+), current_op(200,fy,+), \+ current_op(_,xf,+),
            catch((op(700,xfx,','), fail), error(permission_error(modify,operator,','),_), true),
            current_op(1000,xfy,',')
            """;
        Assert.Single(engine.Query(goal).Solutions());
        ConformanceEvidence.Passed("profile", mode, "managed-vm", "operator_conflicts");
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void GoalDirectivesAndWriterOptions(PrologLanguageMode mode)
    {
        using var output = new StringWriter();
        using var engine = new PrologEngine(mode) { Output = output };
        var loaded = engine.ConsultText(":- write(loaded).\n", "directive.pl");
        if (mode == PrologLanguageMode.StrictIso)
        {
            Assert.False(loaded.Success);
            Assert.Contains(loaded.Diagnostics, d => d.Id == CompilerDiagnosticIds.StrictIsoViolation);
            Assert.Empty(output.ToString());
        }
        else
        {
            Assert.Empty(loaded.Diagnostics);
            Assert.Equal(RunResult.Success, engine.RunPendingGoals());
            Assert.Equal("loaded", output.ToString());
        }
        ConformanceEvidence.Passed("profile", mode, "managed-vm", "goal_directive");

        output.GetStringBuilder().Clear();
        const string write = "write_term(f(a,[b,c]), [spacing(next_argument)])";
        var goal =
            mode == PrologLanguageMode.StrictIso
                ? $"catch(({write},fail),error(domain_error(write_option,spacing(next_argument)),_),true)"
                : write;
        Assert.Single(engine.Query(goal).Solutions());
        Assert.Equal(mode == PrologLanguageMode.StrictIso ? "" : "f(a, [b, c])", output.ToString());
        ConformanceEvidence.Passed("profile", mode, "managed-vm", "write_spacing");
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void ExtensionFlagsAndArithmetic(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        var flag =
            mode == PrologLanguageMode.StrictIso
                ? """
                    catch((current_prolog_flag(occurs_check,_),fail),error(domain_error(prolog_flag,occurs_check),_),true),
                    catch((set_prolog_flag(occurs_check,true),fail),error(domain_error(prolog_flag,occurs_check),_),true),
                    \+ (current_prolog_flag(F,_), F == occurs_check)
                    """
                : """
                    current_prolog_flag(occurs_check,false), set_prolog_flag(occurs_check,true),
                    current_prolog_flag(occurs_check,true), \+ (X = f(X)), var(X)
                    """;
        Assert.Single(engine.Query(flag).Solutions());
        ConformanceEvidence.Passed("profile", mode, "managed-vm", "occurs_check");

        var arithmetic =
            mode == PrologLanguageMode.StrictIso
                ? "catch((_ is rdiv(6,9),fail),error(type_error(evaluable,rdiv/2),_),true)"
                : "X is rdiv(6,9), X == 2r3";
        Assert.Single(engine.Query(arithmetic).Solutions());
        ConformanceEvidence.Passed("profile", mode, "managed-vm", "rational_division");
    }

    [Theory]
    [InlineData(PrologLanguageMode.StrictIso)]
    [InlineData(PrologLanguageMode.Modern)]
    public void ReservedNamesInTextAndAtRuntime(PrologLanguageMode mode)
    {
        using var engine = new PrologEngine(mode);
        var loaded = engine.ConsultText("'$profile_probe'(ok).\n", "reserved.pl");
        if (mode == PrologLanguageMode.StrictIso)
        {
            Assert.False(loaded.Success);
            Assert.Contains(loaded.Diagnostics, d => d.Id == CompilerDiagnosticIds.StrictIsoViolation);
            const string goal = """
                G =.. ['$profile_probe',ok],
                catch((call(G),fail),error(permission_error(access,implementation_specific_feature,'$profile_probe'/1),_),true)
                """;
            Assert.Single(engine.Query(goal).Solutions());
        }
        else
        {
            Assert.Empty(loaded.Diagnostics);
            Assert.Single(engine.Query("G =.. ['$profile_probe',X], call(G), X == ok").Solutions());
        }
        ConformanceEvidence.Passed("profile", mode, "managed-vm", "reserved_name");
    }
}
