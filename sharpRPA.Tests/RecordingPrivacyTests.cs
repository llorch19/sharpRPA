using System.Collections.Generic;
using sharpRPA.Core.Recording;
using Xunit;

namespace sharpRPA.Tests
{
    public class RecordingPrivacyTests
    {
        [Fact]
        public void Sanitize_RemovesSensitiveValueAndValueLikeMetadata()
        {
            var action = new RecordedAction
            {
                ActionType = "type",
                Target = "#password",
                Value = "hunter2",
                Metadata = new Dictionary<string, string>
                {
                    ["selector"] = "#password",
                    ["selectorKind"] = "id",
                    ["sensitive"] = "true",
                    ["text"] = "hunter2"
                }
            };

            var safe = RecordingPrivacy.Sanitize(action);

            Assert.Null(safe.Value);
            Assert.Equal("#password", safe.Target);
            Assert.Equal("id", safe.Metadata["selectorKind"]);
            Assert.Equal("true", safe.Metadata["sensitive"]);
            Assert.False(safe.Metadata.ContainsKey("text"));

            // the caller's action is not mutated
            Assert.Equal("hunter2", action.Value);
        }

        [Fact]
        public void Sanitize_LeavesNonSensitiveValuesAlone()
        {
            var action = new RecordedAction
            {
                ActionType = "type",
                Target = "#email",
                Value = "a@b.com",
                Metadata = new Dictionary<string, string> { ["selector"] = "#email" }
            };

            var safe = RecordingPrivacy.Sanitize(action);

            Assert.Equal("a@b.com", safe.Value);
            Assert.Equal("#email", safe.Metadata["selector"]);
        }

        [Fact]
        public void StagingSink_NeverWritesSensitiveValuesToDisk()
        {
            using (var workspace = new TempWorkspace())
            {
                var service = workspace.CreateRecordingService();
                var session = service.Start("browser", "login");

                session.Sink.Record(new RecordedAction
                {
                    ActionType = "type",
                    Target = "#password",
                    Value = "hunter2",
                    Metadata = new Dictionary<string, string>
                    {
                        ["selector"] = "#password",
                        ["sensitive"] = "true"
                    }
                });

                var info = session.Stop();
                var detail = service.Get(info.Id);

                var stored = Assert.Single(detail.Events);
                Assert.Null(stored.Value);
                Assert.Equal("true", stored.Metadata["sensitive"]);
            }
        }
    }
}
