using D365Architect.Services.Conversion;
using D365Architect.Services.Conversion.Models;
using D365Architect.Tests.TestSupport;
using Xunit;
using static D365Architect.Tests.TestSupport.RibbonFixtures;

namespace D365Architect.Tests.Services.Conversion;

/// <summary>
/// The YAML text of a <see cref="RibbonDefinition"/> (<c>RibbonYamlSerializer</c>/<c>RibbonYamlDeserializer</c>, docs/ribbon-design.md,
/// "YAML shape"): REQ-5 (JavaScript parameters keep the order given), REQ-6 (rules as YAML, by <c>ref</c> or as raw <c>xml</c>), REQ-7 (a label
/// is a single string or per-language values) and the round trip the other requirements rest on (write, read back, write again is identical;
/// an absent key means nothing of that kind, docs/yaml-conventions.md rule 1). The committed example <c>docs/examples/tn_example.ribbon.yml</c>
/// is the sample of the whole shape.
/// </summary>
[Trait("Feature", "ribbons")]
public sealed class RibbonYamlTests
{
    private static string ExampleYaml => File.ReadAllText(Path.Combine(RepositoryRoot.Path, "docs", "examples", "tn_example.ribbon.yml"));

    private static RibbonDefinition FromYaml(string yaml) => RibbonYamlDeserializer.FromYaml(yaml);

    private static RibbonButton OnlyButton(RibbonDefinition definition) => Assert.Single(Assert.Single(definition.Ribbons!).Buttons!);

    private static string Kind(RibbonParameter parameter) =>
        parameter.Crm is not null ? $"crm:{parameter.Crm}"
        : parameter.String is not null ? $"string:{parameter.String}"
        : parameter.Int is not null ? $"int:{parameter.Int}"
        : parameter.Bool is not null ? $"bool:{parameter.Bool.ToString()!.ToLowerInvariant()}"
        : parameter.Decimal is not null ? $"decimal:{parameter.Decimal}"
        : "<empty>";

    /// <summary>A form ribbon with one button whose remaining keys are <paramref name="block"/> (YAML with no indentation of its own).</summary>
    private static string ButtonYaml(string block) =>
        string.Join("\n", ["table: tn_example", "ribbons:", "  - ribbon: form", "    buttons:", "      - id: tn.tn_example.Form.Extend", "        group: Mscrm.Form.tn_example.MainTab.Save", "        sequence: 45", .. block.Split('\n').Select(line => "        " + line)]);

    // The committed example covers every requirement; it must read into the model with the entries its comments describe.
    // Code path: RibbonYamlDeserializer.FromYaml.
    [Fact]
    [Trait("Requirement", "REQ-12")]
    public void FromYaml_TheCommittedExample_ReadsEveryEntryItDescribes()
    {
        var definition = FromYaml(ExampleYaml);

        Expect.Equal("tn_example", definition.Table, "the example is for the table tn_example.");
        Expect.Sequence(["form", "homeGrid"], definition.Ribbons!.Select(ribbon => ribbon.Ribbon).ToList(), "the example touches the form and the home grid ribbons, in that order.");
        var form = definition.Ribbons![0];
        Expect.Sequence(["tn.tn_example.Form.Extend", "tn.tn_example.Form.SaveCopy", "tn.tn_example.Form.Actions", "tn.tn_example.Form.Decide"], form.Buttons!.Select(button => button.Id).ToList(), "REQ-3/4/12: the form's new buttons, flyout and split button.");
        Expect.Equal("flyout", form.Buttons![2].Type ?? "<null>", "REQ-12: Actions is a flyout.");
        Expect.Equal(2, form.Buttons![2].Items!.Count, "REQ-12: the flyout has two child buttons.");
        Expect.Equal("split", form.Buttons![3].Type ?? "<null>", "REQ-12: Decide is a split button.");
        Expect.Sequence(["tn.tn_example.Form.Extensions"], form.Groups!.Select(group => group.Id).ToList(), "REQ-12: the new group.");
        Expect.Sequence(["Mscrm.Form.tn_example.Deactivate"], form.Hide!, "REQ-8: the hidden button.");
        Expect.Sequence(["Mscrm.Form.tn_example.Assign", "Mscrm.Form.tn_example.Delete"], form.Modify!.Select(change => change.Id).ToList(), "REQ-9/10/11: the changed existing buttons.");
        Expect.Equal(6, definition.Commands!.Count, "REQ-9: the top-level commands.");
        Expect.Equal(1, definition.Raw!.CustomActions!.Count, "REQ-6: the raw CustomAction kept verbatim.");
    }

    // REQ-7: "label: Extend" is a single string.
    [Fact]
    [Trait("Requirement", "REQ-7")]
    public void FromYaml_ALabelGivenAsAString_IsALiteral()
    {
        var label = OnlyButton(FromYaml(ButtonYaml("label: Extend"))).Label!;

        Expect.Equal("Extend", label.Text ?? "<null>", "REQ-7: a plain string label should read as literal text.");
        Expect.True(label.Translations is null, "REQ-7: a plain string label has no per-language values.");
    }

    // REQ-7: "label: {1033: Extend, 1036: Prolonger}" is per-language.
    [Fact]
    [Trait("Requirement", "REQ-7")]
    public void FromYaml_ALabelGivenAsLanguageCodes_IsPerLanguage()
    {
        var label = OnlyButton(FromYaml(ButtonYaml("label: {1033: Extend, 1036: Prolonger}"))).Label!;

        Expect.True(label.Text is null, "REQ-7: a per-language label has no literal text.");
        Expect.Equal(2, label.Translations!.Count, "REQ-7: both languages should be read.");
        Expect.Equal("Extend", label.Translations![1033], "REQ-7: 1033 (English) text.");
        Expect.Equal("Prolonger", label.Translations![1036], "REQ-7: 1036 (French) text.");
    }

    // REQ-7: a one-language map stays a map, so export writes back the form the diff has.
    [Fact]
    [Trait("Requirement", "REQ-7")]
    public void RoundTrip_ALabelWithOneLanguage_StaysAMap()
    {
        var definition = Definition(Form(buttons: [new RibbonButton { Id = "tn.tn_example.Form.Extend", Label = Labels((1033, "Extend")), Group = SaveGroup }]));

        var again = FromYaml(RibbonYamlSerializer.ToYaml(definition));

        var label = OnlyButton(again).Label!;
        Expect.True(label.Text is null && label.Translations is { Count: 1 }, "REQ-7: a one-language label should read back as a one-entry map, not a plain string.");
    }

    // REQ-7: the shortest form that reads back the same: a literal as `label: Extend`, a map as `1033: ...` keys, never the model's own property names.
    [Fact]
    [Trait("Requirement", "REQ-7")]
    public void ToYaml_Labels_AreWrittenInTheirShorthandNotAsModelProperties()
    {
        var yaml = RibbonYamlSerializer.ToYaml(Definition(Form(buttons:
        [
            new RibbonButton { Id = "tn.tn_example.Form.One", Label = Label("Extend"), Group = SaveGroup },
            new RibbonButton { Id = "tn.tn_example.Form.Two", Label = Labels((1036, "Prolonger"), (1033, "Extend")), Group = SaveGroup },
        ])));

        Expect.Contains("label: Extend", yaml, "REQ-7: a literal label should be written as `label: Extend`.");
        Expect.Contains("1033: Extend", yaml, "REQ-7: a per-language label should be written as language code keys.");
        Expect.True(yaml.IndexOf("1033: Extend", StringComparison.Ordinal) < yaml.IndexOf("1036: Prolonger", StringComparison.Ordinal), "REQ-7: languages are written in ascending language code order.");
        Expect.True(!yaml.Contains("translations", StringComparison.Ordinal) && !yaml.Contains("text:", StringComparison.Ordinal), $"REQ-7: the label model's property names are not YAML keys. YAML: <{yaml}>.");
    }

    // REQ-5: "parameters: [PrimaryControl, "x"]": an unquoted CrmParameter name is a page value, any other string a string.
    [Fact]
    [Trait("Requirement", "REQ-5")]
    public void FromYaml_Parameters_KeepTheOrderGivenAcrossMixedKinds()
    {
        var yaml = ButtonYaml("""
            command:
                  function: TnExample.log
                  library: tn_/scripts/tn_example.js
                  parameters: [PrimaryControl, "second-string", PrimaryEntityTypeName, 3, true, {decimal: "1.50"}, {string: PrimaryControl}]
            """);

        var parameters = OnlyButton(FromYaml(yaml)).Command!.Parameters!;

        Expect.Sequence(
            ["crm:PrimaryControl", "string:second-string", "crm:PrimaryEntityTypeName", "int:3", "bool:true", "decimal:1.50", "string:PrimaryControl"],
            parameters.Select(Kind).ToList(),
            "REQ-5: parameters should be read in the order written: unquoted CrmParameter names as page values, other strings as strings, integers, booleans, {decimal: ...} as text and {string: ...} as an explicit string.");
    }

    // REQ-5: "A quoted "PrimaryControl" is a string": the YAML scalar style decides, so the writer must quote what would otherwise read back as another kind.
    [Fact]
    [Trait("Requirement", "REQ-5")]
    public void RoundTrip_ParametersThatLookLikeOtherKinds_ComeBackAsTheKindTheyWere()
    {
        RibbonParameter[] parameters = [Crm("PrimaryControl"), StringParameter("PrimaryControl"), StringParameter("x"), StringParameter("true"), StringParameter("3"), new() { Int = 3 }, new() { Bool = true }, new() { Decimal = "1.50" }, Crm("SelectedControlSelectedItemIds")];
        var definition = Definition(Form(buttons: [new RibbonButton { Id = "tn.tn_example.Form.Extend", Group = SaveGroup, Command = JavaScriptCommand("TnExample.log", "tn_/scripts/tn_example.js", parameters) }]));

        var yaml = RibbonYamlSerializer.ToYaml(definition);
        var again = OnlyButton(FromYaml(yaml)).Command!.Parameters!;

        Expect.Sequence(parameters.Select(Kind).ToList(), again.Select(Kind).ToList(), $"REQ-5: every parameter should read back as the same kind in the same order. YAML: <{yaml}>.");
    }

    // The shorthand: `command: Mscrm.SavePrimary` is the id of an existing command, written as no definition.
    [Fact]
    [Trait("Requirement", "REQ-9")]
    public void FromYaml_ACommandGivenAsAString_ReferencesAnExistingCommand()
    {
        var command = OnlyButton(FromYaml(ButtonYaml("command: Mscrm.SavePrimary"))).Command!;

        Expect.True(command.IsReference, "a plain string command should be a reference to an existing command.");
        Expect.Equal("Mscrm.SavePrimary", command.Id ?? "<null>", "the reference should carry the command id.");
        Expect.True(command.Function is null, "a reference defines no function.");
    }

    // REQ-6: "Enable/display rules can be written as YAML, referenced by existing id, or given as raw XML." (`formState: Existing`; `ref: Mscrm.CanWritePrimary`.)
    [Fact]
    [Trait("Requirement", "REQ-6")]
    public void FromYaml_Rules_ReadAsConditionsReferencesOrGroupsAndRawXml()
    {
        var yaml = ButtonYaml("""
            command:
                  function: TnExample.extend
                  library: tn_/scripts/tn_example.js
                  enableRules:
                    - formState: Existing
                    - ref: Mscrm.CanWritePrimary
                    - xml: |
                        <EnableRule Id="tn.tn_example.Form.Extend.Command.EnableRule.3"><CustomRule FunctionName="TnExample.canExtend" Library="$webresource:tn_/scripts/tn_example.js" Default="false" /></EnableRule>
                  displayRules:
                    - or:
                        - formState: Existing
                        - formState: ReadOnly
                    - selectionCount: {min: 1, appliesTo: SelectedEntity}
                    - id: tn.tn_example.Form.Extend.Command.DisplayRule.9
                      formType: Main
                      invert: true
                      default: false
            """);

        var command = OnlyButton(FromYaml(yaml)).Command!;

        var enable = command.EnableRules!;
        Expect.Equal("Existing", enable[0].FormState ?? "<null>", "REQ-6: `formState: Existing` is a condition written as YAML.");
        Expect.Equal("Mscrm.CanWritePrimary", enable[1].Ref ?? "<null>", "REQ-6: `ref:` names an existing rule.");
        Expect.Contains("<CustomRule", enable[2].Xml, "REQ-6: `xml:` holds one whole rule element, verbatim.");
        var display = command.DisplayRules!;
        Expect.Sequence(["Existing", "ReadOnly"], display[0].Or!.Select(condition => condition.FormState!).ToList(), "REQ-6: `or:` lists conditions.");
        Expect.Equal(1, display[1].SelectionCount!.Min!.Value, "REQ-6: selectionCount min.");
        Expect.Equal("SelectedEntity", display[1].SelectionCount!.AppliesTo ?? "<null>", "REQ-6: selectionCount appliesTo.");
        Expect.Equal("tn.tn_example.Form.Extend.Command.DisplayRule.9", display[2].Id ?? "<null>", "REQ-6: a rule may carry its own id.");
        Expect.True(display[2].Invert == true && display[2].Default == false, "REQ-6: `invert` and `default` are read.");
    }

    // The contract for exports: write, read back and write again must give identical text, so a second export/import changes nothing.
    // (docs/yaml-conventions.md; modify-exports-imports skill: "rebuilding what was read back must be byte-identical".)
    [Fact]
    [Trait("Requirement", "REQ-16")]
    public void ToYaml_TheCommittedExample_WrittenReadAndWrittenAgainIsIdentical()
    {
        var first = RibbonYamlSerializer.ToYaml(FromYaml(ExampleYaml));

        var second = RibbonYamlSerializer.ToYaml(FromYaml(first));

        Expect.Equal(first, second, "REQ-16: writing the YAML a second time (after reading the first back) should give identical text.");
    }

    // Reading the example, writing it and reading it again loses nothing the model holds.
    [Fact]
    [Trait("Requirement", "REQ-16")]
    public void RoundTrip_TheCommittedExample_KeepsEveryEntryAndParameter()
    {
        var original = FromYaml(ExampleYaml);

        var again = FromYaml(RibbonYamlSerializer.ToYaml(original));

        Expect.Equal(original.Ribbons!.Sum(ribbon => ribbon.Buttons?.Count ?? 0), again.Ribbons!.Sum(ribbon => ribbon.Buttons?.Count ?? 0), "the same buttons should come back.");
        Expect.Sequence(original.Commands!.Select(command => command.Id!).ToList(), again.Commands!.Select(command => command.Id!).ToList(), "the same top-level commands should come back, in order.");
        var withdraw = again.Ribbons![0].Buttons!.Single(button => button.Id == "tn.tn_example.Form.Actions").Items![1].Command!.Parameters!;
        Expect.Sequence(["crm:PrimaryControl", "string:PrimaryControl", "int:3", "bool:true"], withdraw.Select(Kind).ToList(), "the flyout item's mixed parameters should come back in order and kind.");
        Expect.Equal(original.Raw!.CustomActions![0].Trim(), again.Raw!.CustomActions![0].Trim(), "raw XML should come back verbatim.");
        Expect.Equal(original.Rules!.Display![0].Id ?? "<null>", again.Rules!.Display![0].Id ?? "<null>", "table-level rules should come back.");
    }

    // yaml-conventions rule 1: an absent key means nothing of that kind, so a definition with only a table and one ribbon writes only those keys.
    [Fact]
    [Trait("Requirement", "REQ-2")]
    public void ToYaml_AMinimalDefinition_WritesOnlyTheKeysItHas()
    {
        var yaml = RibbonYamlSerializer.ToYaml(Definition(Form(hide: ["Mscrm.Form.tn_example.Deactivate"])));

        Expect.Contains("table: tn_example", yaml, "the table key should be written.");
        Expect.Contains("hide:", yaml, "the hide list should be written.");
        foreach (var absent in new[] { "buttons:", "groups:", "modify:", "commands:", "rules:", "raw:", "tabs:" })
        {
            Expect.True(!yaml.Contains(absent, StringComparison.Ordinal), $"an absent '{absent}' means nothing of that kind and should not be written. YAML: <{yaml}>.");
        }
    }

    // A button of the default type omits `type`; a flyout writes it.
    [Fact]
    [Trait("Requirement", "REQ-12")]
    public void ToYaml_TheDefaultButtonType_IsOmittedAndFlyoutIsWritten()
    {
        var yaml = RibbonYamlSerializer.ToYaml(Definition(Form(buttons:
        [
            new RibbonButton { Id = "tn.tn_example.Form.Plain", Group = SaveGroup, Command = Reference("Mscrm.SavePrimary") },
            new RibbonButton { Id = "tn.tn_example.Form.Menu", Type = "flyout", Group = SaveGroup, Items = [new RibbonMenuItem { Id = "tn.tn_example.Form.Menu.One", Command = Reference("Mscrm.SavePrimary") }] },
        ])));

        Expect.Equal(1, yaml.Split("type:").Length - 1, $"only the flyout should write a type. YAML: <{yaml}>.");
        Expect.Contains("type: flyout", yaml, "REQ-12: a flyout is written as `type: flyout`.");
    }

    // REQ-12 (amended): `tabs:` still reads (so the validator can refuse it with a clear error rather than the reader failing obscurely).
    [Fact]
    [Trait("Requirement", "REQ-12")]
    public void FromYaml_ATabsEntry_StillReads()
    {
        var yaml = """
            table: tn_example
            ribbons:
              - ribbon: form
                tabs:
                  - id: tn.tn_example.Form.Tab
                    title: Extra
            """;

        var definition = FromYaml(yaml);

        Expect.Equal("tn.tn_example.Form.Tab", Assert.Single(Assert.Single(definition.Ribbons!).Tabs!).Id, "REQ-12: a tabs entry should read, so that import can refuse it with a validation error.");
    }
}
