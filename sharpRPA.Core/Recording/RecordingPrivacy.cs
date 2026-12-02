using System;
using System.Linq;

namespace sharpRPA.Core.Recording
{
    /// <summary>
    /// Central privacy rules for captured actions. A recording may pass through an agent,
    /// a staging file and SQLite, so sensitive values are removed at the sink boundary
    /// instead of relying on every producer to remember.
    /// </summary>
    public static class RecordingPrivacy
    {
        public const string SensitiveKey = "sensitive";

        private static readonly string[] ValueKeys =
        {
            "value", "text", "input", "content", "password"
        };

        public static bool IsSensitive(RecordedAction action)
        {
            if ((action == null) || (action.Metadata == null))
            {
                return false;
            }

            string value;
            if (!action.Metadata.TryGetValue(SensitiveKey, out value))
            {
                value = action.Metadata
                    .Where(pair => string.Equals(pair.Key, SensitiveKey, StringComparison.OrdinalIgnoreCase))
                    .Select(pair => pair.Value)
                    .FirstOrDefault();
            }

            bool parsed;
            return !string.IsNullOrWhiteSpace(value) && bool.TryParse(value.Trim(), out parsed) && parsed;
        }

        /// <summary>
        /// Returns a copy that is safe to persist. Non-sensitive actions are copied as-is;
        /// sensitive ones keep their locator and flag but lose every value-like field.
        /// </summary>
        public static RecordedAction Sanitize(RecordedAction action)
        {
            if (action == null)
            {
                return null;
            }

            var sensitive = IsSensitive(action);

            var safe = new RecordedAction
            {
                ActionType = action.ActionType,
                Target = action.Target,
                Value = sensitive ? null : action.Value,
                Timestamp = action.Timestamp
            };

            if (action.Metadata != null)
            {
                foreach (var pair in action.Metadata)
                {
                    if (sensitive && IsValueLikeKey(pair.Key))
                    {
                        continue;
                    }

                    safe.Metadata[pair.Key] = pair.Value;
                }
            }

            if (sensitive)
            {
                safe.Metadata[SensitiveKey] = "true";
            }

            return safe;
        }

        private static bool IsValueLikeKey(string key)
        {
            if (string.IsNullOrEmpty(key))
            {
                return false;
            }

            return ValueKeys.Any(candidate => key.IndexOf(candidate, StringComparison.OrdinalIgnoreCase) >= 0);
        }
    }
}
