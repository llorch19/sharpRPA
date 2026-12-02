using sharpRPA.Core.Recording;
using Xunit;

namespace sharpRPA.Tests
{
    public class BrowserEventRecorderTests
    {
        [Fact]
        public void FromPayload_ReadsActionTargetValueAndMetadata()
        {
            var payload = "{\"actionType\":\"type\",\"target\":\"#email\",\"value\":\"a@b.com\",\"metadata\":"
                + "{\"selector\":\"#email\",\"selectorKind\":\"id\",\"kind\":\"ui_element\",\"pageUrl\":\"https://example.com\"}}";

            var action = BrowserEventRecorder.FromPayload(payload);

            Assert.NotNull(action);
            Assert.Equal("type", action.ActionType);
            Assert.Equal("#email", action.Target);
            Assert.Equal("a@b.com", action.Value);
            Assert.Equal("id", action.Metadata["selectorKind"]);
            Assert.Equal("https://example.com", action.Metadata["pageUrl"]);
        }

        [Fact]
        public void FromPayload_KeepsSensitiveFlagAndDropsNothing()
        {
            var payload = "{\"actionType\":\"type\",\"target\":\"#password\",\"value\":null,\"metadata\":"
                + "{\"selector\":\"#password\",\"selectorKind\":\"id\",\"sensitive\":true}}";

            var action = BrowserEventRecorder.FromPayload(payload);

            Assert.NotNull(action);
            Assert.Null(action.Value);
            Assert.Equal("true", action.Metadata["sensitive"]);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("not json")]
        [InlineData("{\"actionType\":\"click\"}")]
        [InlineData("{\"target\":\"#save\"}")]
        public void FromPayload_RejectsIncompletePayloads(string payload)
        {
            Assert.Null(BrowserEventRecorder.FromPayload(payload));
        }
    }
}
