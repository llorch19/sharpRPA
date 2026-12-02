using System;
using System.Collections.Generic;
using System.Data;
using sharpRPA.Core.AutomationCommands;
using sharpRPA.Core.Storage;
using ScriptAction = sharpRPA.Core.Script.ScriptAction;
using ScriptModel = sharpRPA.Core.Script.Script;

namespace sharpRPA.Core.Recording
{
    public sealed class RecordingScriptOptions
    {
        public string InstanceName { get; set; } = "default";

        /// <summary>Emit a "Create Browser" command before the first browser action.</summary>
        public bool IncludeBrowserCreate { get; set; } = true;

        /// <summary>Emit a "Close Browser" command after the last browser action.</summary>
        public bool IncludeBrowserClose { get; set; }

        /// <summary>Merge noisy input events and duplicate navigations before mapping.</summary>
        public bool NormalizeEvents { get; set; } = true;

        public RecordedActionNormalizationOptions Normalization { get; set; } = new RecordedActionNormalizationOptions();
    }

    public sealed class RecordingScriptBuildResult
    {
        public string Xml { get; set; }
        public int CommandCount { get; set; }
        public int OriginalEventCount { get; set; }
        public int NormalizedEventCount { get; set; }
        public int MergedInputEvents { get; set; }
        public int DroppedDuplicateNavigations { get; set; }
        public int DroppedDuplicateClicks { get; set; }
        public List<string> Warnings { get; set; } = new List<string>();
        public List<string> SkippedActions { get; set; } = new List<string>();
    }

    /// <summary>
    /// Turns captured <see cref="RecordedAction"/> events into a runnable sharpRPA script.
    /// The mapping is intentionally conservative: anything that cannot be represented as a
    /// cross-platform browser command is reported as a warning instead of being guessed.
    /// </summary>
    public sealed class RecordingScriptBuilder
    {
        public RecordingScriptBuildResult Build(RecordingDetail recording, RecordingScriptOptions options = null)
        {
            if (recording == null)
            {
                throw new ArgumentNullException(nameof(recording));
            }

            return Build(recording.Events, options);
        }

        public RecordingScriptBuildResult Build(IEnumerable<RecordedAction> recordedActions, RecordingScriptOptions options = null)
        {
            options = options ?? new RecordingScriptOptions();
            var instance = string.IsNullOrWhiteSpace(options.InstanceName) ? "default" : options.InstanceName.Trim();

            var result = new RecordingScriptBuildResult();
            var commands = new List<ScriptCommand>();

            var actions = recordedActions;
            if (options.NormalizeEvents)
            {
                var normalized = new RecordedActionNormalizer().Normalize(recordedActions, options.Normalization);

                result.OriginalEventCount = normalized.OriginalCount;
                result.NormalizedEventCount = normalized.ActionCount;
                result.MergedInputEvents = normalized.MergedInputEvents;
                result.DroppedDuplicateNavigations = normalized.DroppedDuplicateNavigations;
                result.DroppedDuplicateClicks = normalized.DroppedDuplicateClicks;
                actions = normalized.Actions;
            }

            foreach (var action in actions ?? new List<RecordedAction>())
            {
                if (action == null)
                {
                    continue;
                }

                var type = Normalize(action.ActionType);

                switch (type)
                {
                    case "navigate":
                    case "goto":
                    case "open":
                        AddNavigate(commands, action, instance, result);
                        break;

                    case "click":
                    case "invoke click":
                        AddElementAction(commands, action, instance, "Invoke Click", null, result);
                        break;

                    case "type":
                    case "text":
                    case "input":
                    case "fill":
                    case "set text":
                        AddTextAction(commands, action, instance, result);
                        break;

                    case "key":
                    case "press":
                    case "select":
                    case "change":
                    case "scroll":
                    case "hover":
                    default:
                        result.SkippedActions.Add(Describe(action));
                        result.Warnings.Add("Skipped '" + (action.ActionType ?? "unknown") + "' on '" + (action.Target ?? string.Empty)
                            + "': no cross-platform browser command mapping yet.");
                        break;
                }
            }

            if ((commands.Count > 0) && options.IncludeBrowserCreate)
            {
                commands.Insert(0, new SeleniumBrowserCreateCommand
                {
                    v_InstanceName = instance,
                    DefaultPause = 0
                });
            }

            if ((commands.Count > 0) && options.IncludeBrowserClose)
            {
                commands.Add(new SeleniumBrowserCloseCommand
                {
                    v_InstanceName = instance,
                    DefaultPause = 0
                });
            }

            var script = new ScriptModel();
            var lineNumber = 1;

            foreach (var command in commands)
            {
                command.LineNumber = lineNumber++;
                script.Commands.Add(new ScriptAction { ScriptCommand = command });
            }

            result.CommandCount = commands.Count;
            result.Xml = ScriptModel.SerializeToString(script);
            return result;
        }

        private static void AddNavigate(List<ScriptCommand> commands, RecordedAction action, string instance, RecordingScriptBuildResult result)
        {
            var url = action.Value;
            if (string.IsNullOrWhiteSpace(url))
            {
                url = Metadata(action, "url") ?? Metadata(action, "pageUrl");
            }

            if (string.IsNullOrWhiteSpace(url))
            {
                url = action.Target;
            }

            if (string.IsNullOrWhiteSpace(url))
            {
                result.SkippedActions.Add(Describe(action));
                result.Warnings.Add("Skipped navigate: no URL was captured.");
                return;
            }

            commands.Add(new SeleniumBrowserNavigateURLCommand
            {
                v_InstanceName = instance,
                v_URL = url.Trim(),
                DefaultPause = 0
            });
        }

        private static void AddTextAction(List<ScriptCommand> commands, RecordedAction action, string instance, RecordingScriptBuildResult result)
        {
            if (IsSensitive(action))
            {
                result.SkippedActions.Add(Describe(action));
                result.Warnings.Add("Skipped text input on '" + (action.Target ?? string.Empty) + "': marked sensitive, values are never persisted.");
                return;
            }

            AddElementAction(commands, action, instance, "Set Text", action.Value ?? string.Empty, result);
        }

        private static void AddElementAction(
            List<ScriptCommand> commands,
            RecordedAction action,
            string instance,
            string elementAction,
            string textToSet,
            RecordingScriptBuildResult result)
        {
            var selector = Metadata(action, "selector");
            if (string.IsNullOrWhiteSpace(selector))
            {
                selector = action.Target;
            }

            if (string.IsNullOrWhiteSpace(selector))
            {
                result.SkippedActions.Add(Describe(action));
                result.Warnings.Add("Skipped " + elementAction + ": no selector was captured.");
                return;
            }

            var selectorKind = Metadata(action, "selectorKind");
            string searchType;
            var searchParameter = NormalizeSelector(selector, selectorKind, out searchType);

            var command = new SeleniumBrowserElementActionCommand
            {
                v_InstanceName = instance,
                v_SeleniumSearchType = searchType,
                v_SeleniumSearchParameter = searchParameter,
                v_SeleniumElementAction = elementAction,
                DefaultPause = 0
            };

            if (elementAction == "Set Text")
            {
                command.v_WebActionParameterTable = CreateParameterTable("Text To Set", textToSet);
            }

            commands.Add(command);
        }

        private static DataTable CreateParameterTable(string name, string value)
        {
            var table = new DataTable { TableName = "RecordingParamTable" };
            table.Columns.Add("Parameter Name");
            table.Columns.Add("Parameter Value");
            var row = table.NewRow();
            row["Parameter Name"] = name;
            row["Parameter Value"] = value ?? string.Empty;
            table.Rows.Add(row);
            return table;
        }

        private static string NormalizeSelector(string selector, string selectorKind, out string searchType)
        {
            selector = selector.Trim();
            var kind = (selectorKind ?? string.Empty).Trim().ToLowerInvariant();

            switch (kind)
            {
                case "id":
                    searchType = "Find Element By ID";
                    return selector.StartsWith("#", StringComparison.Ordinal) ? selector.Substring(1) : selector;

                case "name":
                    searchType = "Find Element By Name";
                    return selector;

                case "xpath":
                    searchType = "Find Element By XPath";
                    return selector;

                case "class":
                case "classname":
                    searchType = "Find Element By Class Name";
                    return selector.StartsWith(".", StringComparison.Ordinal) ? selector.Substring(1) : selector;

                case "css":
                case "testid":
                case "data-testid":
                case "tag":
                case "tagname":
                    // "Find Element By Tag Name" passes the value straight to Locator(), so a
                    // full CSS expression (e.g. [data-testid="save"]) works here too.
                    searchType = "Find Element By Tag Name";
                    return selector;
            }

            return InferSelector(selector, out searchType);
        }

        private static string InferSelector(string selector, out string searchType)
        {
            if (selector.StartsWith("//", StringComparison.Ordinal) || selector.StartsWith("/", StringComparison.Ordinal))
            {
                searchType = "Find Element By XPath";
                return selector;
            }

            if (selector.StartsWith("#", StringComparison.Ordinal))
            {
                searchType = "Find Element By ID";
                return selector.Substring(1);
            }

            if (selector.StartsWith(".", StringComparison.Ordinal))
            {
                searchType = "Find Element By Class Name";
                return selector.Substring(1);
            }

            searchType = "Find Element By Tag Name";
            return selector;
        }

        private static bool IsSensitive(RecordedAction action)
        {
            return RecordingPrivacy.IsSensitive(action);
        }

        private static string Metadata(RecordedAction action, string key)
        {
            if ((action == null) || (action.Metadata == null))
            {
                return null;
            }

            string value;
            if (action.Metadata.TryGetValue(key, out value))
            {
                return value;
            }

            foreach (var pair in action.Metadata)
            {
                if (string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase))
                {
                    return pair.Value;
                }
            }

            return null;
        }

        private static string Normalize(string value)
        {
            return (value ?? string.Empty).Trim().ToLowerInvariant();
        }

        private static string Describe(RecordedAction action)
        {
            return (action.ActionType ?? "unknown") + " -> " + (action.Target ?? string.Empty);
        }
    }
}
