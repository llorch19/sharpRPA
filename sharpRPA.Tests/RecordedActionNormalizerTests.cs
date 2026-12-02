using System;
using System.Collections.Generic;
using sharpRPA.Core.AutomationCommands;
using sharpRPA.Core.Recording;
using Xunit;
using ScriptModel = sharpRPA.Core.Script.Script;

namespace sharpRPA.Tests
{
    public class RecordedActionNormalizerTests
    {
        private static readonly DateTimeOffset Start = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

        private static RecordedAction Input(string selector, string value, int offsetMs)
        {
            return new RecordedAction
            {
                ActionType = "type",
                Target = selector,
                Value = value,
                Timestamp = Start.AddMilliseconds(offsetMs),
                Metadata = new Dictionary<string, string>
                {
                    ["selector"] = selector,
                    ["selectorKind"] = "id"
                }
            };
        }

        [Fact]
        public void Normalize_MergesConsecutiveInputOnTheSameElement()
        {
            var result = new RecordedActionNormalizer().Normalize(new[]
            {
                Input("#email", "a", 0),
                Input("#email", "a@", 100),
                Input("#email", "a@b.com", 200)
            });

            Assert.Single(result.Actions);
            Assert.Equal("a@b.com", result.Actions[0].Value);
            Assert.Equal(2, result.MergedInputEvents);
            Assert.Equal(3, result.OriginalCount);
        }

        [Fact]
        public void Normalize_KeepsInputOnDifferentElements()
        {
            var result = new RecordedActionNormalizer().Normalize(new[]
            {
                Input("#email", "a@b.com", 0),
                Input("#name", "Ada", 100)
            });

            Assert.Equal(2, result.Actions.Count);
            Assert.Equal(0, result.MergedInputEvents);
        }

        [Fact]
        public void Normalize_DoesNotMergeOutsideTheWindow()
        {
            var result = new RecordedActionNormalizer().Normalize(new[]
            {
                Input("#email", "a", 0),
                Input("#email", "b", 5000)
            });

            Assert.Equal(2, result.Actions.Count);
        }

        [Fact]
        public void Normalize_DoesNotMergeSensitiveValues()
        {
            var sensitive = Input("#password", "secret", 0);
            sensitive.Metadata["sensitive"] = "true";

            var result = new RecordedActionNormalizer().Normalize(new[]
            {
                sensitive,
                Input("#password", "secret2", 100)
            });

            Assert.Equal(2, result.Actions.Count);
            Assert.Equal(0, result.MergedInputEvents);
        }

        [Fact]
        public void Normalize_CollapsesDuplicateNavigations()
        {
            var result = new RecordedActionNormalizer().Normalize(new[]
            {
                new RecordedAction { ActionType = "navigate", Target = "https://example.com" },
                new RecordedAction { ActionType = "navigate", Target = "https://example.com" },
                new RecordedAction { ActionType = "navigate", Target = "https://example.com/next" }
            });

            Assert.Equal(2, result.Actions.Count);
            Assert.Equal(1, result.DroppedDuplicateNavigations);
        }

        [Fact]
        public void Normalize_CanDropRapidDuplicateClicks()
        {
            var result = new RecordedActionNormalizer().Normalize(
                new[]
                {
                    new RecordedAction { ActionType = "click", Target = "#save", Timestamp = Start },
                    new RecordedAction { ActionType = "click", Target = "#save", Timestamp = Start.AddMilliseconds(50) },
                    new RecordedAction { ActionType = "click", Target = "#save", Timestamp = Start.AddMilliseconds(2000) }
                },
                new RecordedActionNormalizationOptions { DuplicateClickWindowMs = 300 });

            Assert.Equal(2, result.Actions.Count);
            Assert.Equal(1, result.DroppedDuplicateClicks);
        }

        [Fact]
        public void Builder_UsesNormalizedEvents()
        {
            var result = new RecordingScriptBuilder().Build(new[]
            {
                Input("#email", "a", 0),
                Input("#email", "a@b.com", 100)
            });

            Assert.Equal(1, result.NormalizedEventCount);
            Assert.Equal(2, result.OriginalEventCount);
            Assert.Equal(1, result.MergedInputEvents);
            Assert.Equal(2, result.CommandCount);

            var script = ScriptModel.DeserializeXML(result.Xml);
            var type = Assert.IsType<SeleniumBrowserElementActionCommand>(script.Commands[1].ScriptCommand);
            Assert.Equal("a@b.com", type.v_WebActionParameterTable.Rows[0]["Parameter Value"]);
        }
    }
}
