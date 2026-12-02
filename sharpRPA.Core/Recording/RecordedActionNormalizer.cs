using System;
using System.Collections.Generic;

namespace sharpRPA.Core.Recording
{
    public sealed class RecordedActionNormalizationOptions
    {
        /// <summary>
        /// Consecutive text input events for the same element within this window are
        /// merged into one action that keeps the final value. Set to 0 to disable.
        /// </summary>
        public int MergeInputWindowMs { get; set; } = 1500;

        /// <summary>
        /// Repeated clicks on the same element within this window are dropped. Defaults
        /// to 0 (disabled) because a fast double-click can be intentional.
        /// </summary>
        public int DuplicateClickWindowMs { get; set; }

        public bool CollapseDuplicateNavigations { get; set; } = true;
    }

    public sealed class RecordedActionNormalizationResult
    {
        public int OriginalCount { get; set; }
        public int MergedInputEvents { get; set; }
        public int DroppedDuplicateClicks { get; set; }
        public int DroppedDuplicateNavigations { get; set; }

        public List<RecordedAction> Actions { get; } = new List<RecordedAction>();

        public int ActionCount
        {
            get { return Actions.Count; }
        }
    }

    /// <summary>
    /// Cleans up raw capture streams before they become a script: repeated input events
    /// collapse to their final value, duplicate navigations disappear and optional click
    /// de-duplication removes accidental double fires. Pure and deterministic, so it is
    /// safe to run both on live captures and on stored recordings.
    /// </summary>
    public sealed class RecordedActionNormalizer
    {
        public RecordedActionNormalizationResult Normalize(
            IEnumerable<RecordedAction> actions,
            RecordedActionNormalizationOptions options = null)
        {
            options = options ?? new RecordedActionNormalizationOptions();
            var result = new RecordedActionNormalizationResult();

            foreach (var action in actions ?? new List<RecordedAction>())
            {
                if (action == null)
                {
                    continue;
                }

                result.OriginalCount++;

                var type = Normalize(action.ActionType);
                var last = result.Actions.Count == 0 ? null : result.Actions[result.Actions.Count - 1];

                if (IsTextInput(type) && TryMergeInput(last, action, type, options, result))
                {
                    continue;
                }

                if (type == "click" && IsDuplicateClick(last, action, options))
                {
                    result.DroppedDuplicateClicks++;
                    continue;
                }

                if ((type == "navigate") && options.CollapseDuplicateNavigations && IsDuplicateNavigation(last, action))
                {
                    result.DroppedDuplicateNavigations++;
                    continue;
                }

                result.Actions.Add(Clone(action));
            }

            return result;
        }

        private static bool TryMergeInput(
            RecordedAction last,
            RecordedAction current,
            string type,
            RecordedActionNormalizationOptions options,
            RecordedActionNormalizationResult result)
        {
            if ((options.MergeInputWindowMs <= 0) || (last == null))
            {
                return false;
            }

            if (!IsTextInput(Normalize(last.ActionType)) || IsSensitive(last) || IsSensitive(current))
            {
                return false;
            }

            if (!string.Equals(SelectorOf(last), SelectorOf(current), StringComparison.Ordinal))
            {
                return false;
            }

            var gap = (current.Timestamp - last.Timestamp).TotalMilliseconds;
            if ((gap < 0) || (gap > options.MergeInputWindowMs))
            {
                return false;
            }

            // keep the final value, and treat the merged action as ending at the last keystroke
            last.Value = current.Value;
            last.Timestamp = current.Timestamp;
            result.MergedInputEvents++;
            return true;
        }

        private static bool IsDuplicateClick(RecordedAction last, RecordedAction current, RecordedActionNormalizationOptions options)
        {
            if ((options.DuplicateClickWindowMs <= 0) || (last == null))
            {
                return false;
            }

            if (Normalize(last.ActionType) != "click")
            {
                return false;
            }

            if (!string.Equals(SelectorOf(last), SelectorOf(current), StringComparison.Ordinal))
            {
                return false;
            }

            var gap = (current.Timestamp - last.Timestamp).TotalMilliseconds;
            return (gap >= 0) && (gap <= options.DuplicateClickWindowMs);
        }

        private static bool IsDuplicateNavigation(RecordedAction last, RecordedAction current)
        {
            if ((last == null) || (Normalize(last.ActionType) != "navigate"))
            {
                return false;
            }

            var previousUrl = last.Value;
            if (string.IsNullOrWhiteSpace(previousUrl))
            {
                previousUrl = last.Target;
            }

            var currentUrl = current.Value;
            if (string.IsNullOrWhiteSpace(currentUrl))
            {
                currentUrl = current.Target;
            }

            return !string.IsNullOrWhiteSpace(previousUrl)
                && string.Equals(previousUrl, currentUrl, StringComparison.Ordinal);
        }

        private static bool IsTextInput(string type)
        {
            return (type == "type") || (type == "text") || (type == "input") || (type == "fill") || (type == "set text");
        }

        private static bool IsSensitive(RecordedAction action)
        {
            return RecordingPrivacy.IsSensitive(action);
        }

        private static string SelectorOf(RecordedAction action)
        {
            if ((action.Metadata != null) && action.Metadata.TryGetValue("selector", out var selector) && !string.IsNullOrWhiteSpace(selector))
            {
                return selector;
            }

            return action.Target ?? string.Empty;
        }

        private static string Normalize(string value)
        {
            return (value ?? string.Empty).Trim().ToLowerInvariant();
        }

        private static RecordedAction Clone(RecordedAction action)
        {
            var clone = new RecordedAction
            {
                ActionType = action.ActionType,
                Target = action.Target,
                Value = action.Value,
                Timestamp = action.Timestamp
            };

            if (action.Metadata != null)
            {
                foreach (var pair in action.Metadata)
                {
                    clone.Metadata[pair.Key] = pair.Value;
                }
            }

            return clone;
        }
    }
}
