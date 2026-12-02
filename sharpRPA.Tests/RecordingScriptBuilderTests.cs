using System;
using System.Collections.Generic;
using System.Linq;
using sharpRPA.Core.AutomationCommands;
using sharpRPA.Core.Recording;
using sharpRPA.Core.Services;
using Xunit;
using ScriptModel = sharpRPA.Core.Script.Script;

namespace sharpRPA.Tests
{
    public class RecordingScriptBuilderTests
    {
        [Fact]
        public void Build_MapsBrowserEventsToRunnableCommands()
        {
            var events = new[]
            {
                new RecordedAction
                {
                    ActionType = "navigate",
                    Target = "https://example.com/checkout",
                    Metadata = new Dictionary<string, string> { ["kind"] = "url" }
                },
                new RecordedAction
                {
                    ActionType = "click",
                    Target = "//button[@id='save']",
                    Metadata = new Dictionary<string, string>
                    {
                        ["selector"] = "//button[@id='save']",
                        ["selectorKind"] = "xpath"
                    }
                },
                new RecordedAction
                {
                    ActionType = "type",
                    Target = "#email",
                    Value = "a@b.com",
                    Metadata = new Dictionary<string, string>
                    {
                        ["selector"] = "#email",
                        ["selectorKind"] = "id"
                    }
                }
            };

            var result = new RecordingScriptBuilder().Build(events);

            Assert.Equal(4, result.CommandCount);
            Assert.Empty(result.Warnings);
            Assert.Empty(result.SkippedActions);

            var script = ScriptModel.DeserializeXML(result.Xml);
            Assert.Equal(4, script.Commands.Count);
            Assert.Equal(new[] { 1, 2, 3, 4 }, script.Commands.Select(action => action.ScriptCommand.LineNumber).ToArray());

            Assert.IsType<SeleniumBrowserCreateCommand>(script.Commands[0].ScriptCommand);

            var navigate = Assert.IsType<SeleniumBrowserNavigateURLCommand>(script.Commands[1].ScriptCommand);
            Assert.Equal("https://example.com/checkout", navigate.v_URL);

            var click = Assert.IsType<SeleniumBrowserElementActionCommand>(script.Commands[2].ScriptCommand);
            Assert.Equal("Find Element By XPath", click.v_SeleniumSearchType);
            Assert.Equal("//button[@id='save']", click.v_SeleniumSearchParameter);
            Assert.Equal("Invoke Click", click.v_SeleniumElementAction);

            var type = Assert.IsType<SeleniumBrowserElementActionCommand>(script.Commands[3].ScriptCommand);
            Assert.Equal("Find Element By ID", type.v_SeleniumSearchType);
            Assert.Equal("email", type.v_SeleniumSearchParameter);
            Assert.Equal("Set Text", type.v_SeleniumElementAction);
            Assert.Equal("a@b.com", type.v_WebActionParameterTable.Rows[0]["Parameter Value"]);

            var validation = new ScriptCatalog().ValidateXml(result.Xml);
            Assert.True(validation.IsValid, string.Join("; ", validation.Errors));
        }

        [Fact]
        public void Build_UsesCssForTestIdAndFallsBackToTagName()
        {
            var events = new[]
            {
                new RecordedAction
                {
                    ActionType = "click",
                    Target = "[data-testid=\"save\"]",
                    Metadata = new Dictionary<string, string>
                    {
                        ["selector"] = "[data-testid=\"save\"]",
                        ["selectorKind"] = "testid"
                    }
                }
            };

            var result = new RecordingScriptBuilder().Build(events);
            var script = ScriptModel.DeserializeXML(result.Xml);

            var click = Assert.IsType<SeleniumBrowserElementActionCommand>(script.Commands[1].ScriptCommand);
            Assert.Equal("Find Element By Tag Name", click.v_SeleniumSearchType);
            Assert.Equal("[data-testid=\"save\"]", click.v_SeleniumSearchParameter);
        }

        [Fact]
        public void Build_SkipsSensitiveInputWithoutCreatingACommand()
        {
            var events = new[]
            {
                new RecordedAction
                {
                    ActionType = "type",
                    Target = "#password",
                    Value = "hunter2",
                    Metadata = new Dictionary<string, string>
                    {
                        ["selector"] = "#password",
                        ["selectorKind"] = "id",
                        ["sensitive"] = "true"
                    }
                }
            };

            var result = new RecordingScriptBuilder().Build(events);

            Assert.Equal(0, result.CommandCount);
            Assert.Contains(result.Warnings, warning => warning.Contains("sensitive"));
            Assert.DoesNotContain("hunter2", result.Xml);
        }

        [Fact]
        public void Build_ReportsUnsupportedActionsAsWarnings()
        {
            var events = new[]
            {
                new RecordedAction { ActionType = "scroll", Target = "body" },
                new RecordedAction { ActionType = "navigate" }
            };

            var result = new RecordingScriptBuilder().Build(events);

            Assert.Equal(0, result.CommandCount);
            Assert.Equal(2, result.Warnings.Count);
            Assert.Equal(2, result.SkippedActions.Count);
        }

        [Fact]
        public void Build_SupportsOptionalBrowserLifecycleCommands()
        {
            var events = new[]
            {
                new RecordedAction { ActionType = "navigate", Target = "https://example.com" }
            };

            var result = new RecordingScriptBuilder().Build(
                events,
                new RecordingScriptOptions { InstanceName = "work", IncludeBrowserClose = true });

            var script = ScriptModel.DeserializeXML(result.Xml);
            Assert.Equal(3, script.Commands.Count);
            Assert.Equal("work", ((SeleniumBrowserCreateCommand)script.Commands[0].ScriptCommand).v_InstanceName);
            Assert.Equal("work", ((SeleniumBrowserCloseCommand)script.Commands[2].ScriptCommand).v_InstanceName);
        }
    }
}
