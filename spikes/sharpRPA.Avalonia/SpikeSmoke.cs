using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using sharpRPA.Core.Services;

namespace sharpRPA.Avalonia
{
    /// <summary>
    /// Headless MVP self-test. It does not touch the network, the browser or any
    /// Windows-only command, so it is deterministic on every OS:
    ///   catalog -> validate -> inspect -> run -> live log -> cancel -> command catalog.
    /// Usage: --smoke
    /// </summary>
    internal static class SpikeSmoke
    {
        private const string FlowScript = @"<?xml version=""1.0"" encoding=""utf-8""?>
<Script xmlns:xsi=""http://www.w3.org/2001/XMLSchema-instance"" xmlns:xsd=""http://www.w3.org/2001/XMLSchema"">
  <Commands>
    <ScriptAction>
      <ScriptCommand xsi:type=""VariableCommand"" CommandName=""VariableCommand"" IsCommented=""false"" SelectionName=""Variable - Set Variable"" DefaultPause=""250"" LineNumber=""1"" PauseBeforeExeucution=""false"" CommandEnabled=""true"" v_userVariableName=""vUserVar"" v_Input=""a,b,c"" />
    </ScriptAction>
    <ScriptAction>
      <ScriptCommand xsi:type=""MessageBoxCommand"" CommandName=""MessageBoxCommand"" IsCommented=""false"" SelectionName=""Message Box - Show Message"" DefaultPause=""250"" LineNumber=""2"" PauseBeforeExeucution=""false"" CommandEnabled=""true"" v_Message=""[vUserVar]"" v_AutoCloseAfter=""0"" />
    </ScriptAction>
    <ScriptAction>
      <ScriptCommand xsi:type=""StringSplitCommand"" CommandName=""StringSplitCommand"" IsCommented=""false"" SelectionName=""String - Split"" DefaultPause=""250"" LineNumber=""3"" PauseBeforeExeucution=""false"" CommandEnabled=""true"" v_userVariableName=""vUserVar"" v_splitCharacter="","" v_applyToVariableName=""default"" />
    </ScriptAction>
    <ScriptAction>
      <ScriptCommand xsi:type=""BeginLoopCommand"" CommandName=""BeginLoopCommand"" IsCommented=""false"" SelectionName=""Loop - Begin Loop"" DefaultPause=""250"" LineNumber=""4"" PauseBeforeExeucution=""false"" CommandEnabled=""true"" v_LoopType=""Loop Through List"" v_LoopParameter=""default"" />
      <AdditionalScriptCommands>
        <ScriptCommand xsi:type=""MessageBoxCommand"" CommandName=""MessageBoxCommand"" IsCommented=""false"" SelectionName=""Message Box - Show Message"" DefaultPause=""250"" LineNumber=""5"" PauseBeforeExeucution=""false"" CommandEnabled=""true"" v_Message=""[default]"" v_AutoCloseAfter=""0"" />
      </AdditionalScriptCommands>
      <AdditionalScriptCommands>
        <ScriptCommand xsi:type=""EndLoopCommand"" CommandName=""EndLoopCommand"" IsCommented=""false"" SelectionName=""Loop - End Loop"" DefaultPause=""0"" LineNumber=""6"" PauseBeforeExeucution=""false"" CommandEnabled=""true"" />
      </AdditionalScriptCommands>
    </ScriptAction>
  </Commands>
  <Variables>
    <ScriptVariable>
      <currentPosition>0</currentPosition>
      <variableName>vUserVar</variableName>
      <variableValue xsi:type=""xsd:string""></variableValue>
    </ScriptVariable>
    <ScriptVariable>
      <currentPosition>0</currentPosition>
      <variableName>default</variableName>
      <variableValue xsi:type=""xsd:string""></variableValue>
    </ScriptVariable>
  </Variables>
</Script>";

        private const string CancelScript = @"<?xml version=""1.0"" encoding=""utf-8""?>
<Script xmlns:xsi=""http://www.w3.org/2001/XMLSchema-instance"" xmlns:xsd=""http://www.w3.org/2001/XMLSchema"">
  <Commands>
    <ScriptAction>
      <ScriptCommand xsi:type=""PauseCommand"" CommandName=""PauseCommand"" IsCommented=""false"" SelectionName=""Pause Script"" DefaultPause=""0"" LineNumber=""1"" PauseBeforeExeucution=""false"" CommandEnabled=""true"" v_PauseLength=""30000"" />
    </ScriptAction>
  </Commands>
  <Variables />
</Script>";

        public static int Run(string[] args)
        {
            var directory = Path.Combine(Path.GetTempPath(), "sharprpa-avalonia-smoke-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);

            var failures = new StringBuilder();
            var checks = 0;

            try
            {
                Console.WriteLine("spike smoke: " + directory);

                var flowPath = Path.Combine(directory, "flow.xml");
                var cancelPath = Path.Combine(directory, "cancel.xml");
                File.WriteAllText(flowPath, FlowScript, new UTF8Encoding(false));
                File.WriteAllText(cancelPath, CancelScript, new UTF8Encoding(false));

                var catalog = new ScriptCatalog(directory);
                var listings = catalog.ListScripts();
                Check(failures, ref checks, listings.Count == 2, "catalog lists both fixture scripts");

                var validation = catalog.ValidateScript(flowPath);
                Check(failures, ref checks, validation.IsValid,
                    "flow script validates" + (validation.IsValid ? string.Empty : ": " + string.Join("; ", validation.Errors)));

                var detail = catalog.GetScript(flowPath);
                Check(failures, ref checks, detail.Commands.Count >= 4, "flow script exposes flattened commands");
                Check(failures, ref checks, detail.Variables.Count == 2, "flow script exposes variables");

                var runs = new ScriptRunManager();

                var flowRun = runs.Start(flowPath, timeoutSeconds: 30);
                Check(failures, ref checks, runs.WaitForCompletion(flowRun.Id, TimeSpan.FromSeconds(40)), "flow run completes");

                var flowDone = runs.Get(flowRun.Id);
                Check(failures, ref checks, flowDone.Status == "succeeded",
                    "flow run succeeds (status=" + flowDone.Status + (string.IsNullOrEmpty(flowDone.Error) ? string.Empty : " error=" + flowDone.Error) + ")");
                Check(failures, ref checks, flowDone.Log.Count >= 4, "flow run streams a live log");
                Check(failures, ref checks, flowDone.Log.Any(line => line.Contains("MESSAGE")), "flow run surfaces message boxes as log lines");

                var cancelRun = runs.Start(cancelPath, timeoutSeconds: 30);
                Thread.Sleep(300);
                Check(failures, ref checks, runs.Cancel(cancelRun.Id), "cancel request is accepted");
                Check(failures, ref checks, runs.WaitForCompletion(cancelRun.Id, TimeSpan.FromSeconds(10)), "cancelled run completes promptly");

                var cancelDone = runs.Get(cancelRun.Id);
                Check(failures, ref checks, cancelDone.Status == "cancelled", "cancel stops a long-running script (status=" + cancelDone.Status + ")");

                var commands = new CommandCatalog();
                var summaries = commands.ListSummaries();
                Check(failures, ref checks, summaries.Count > 0, "command catalog is discoverable");
                Check(failures, ref checks, summaries.Any(command => command.TypeName == "MessageBoxCommand"), "catalog contains cross-platform commands");

                var described = commands.Describe("MessageBoxCommand");
                Check(failures, ref checks, described != null && described.Properties.Count > 0, "command metadata exposes parameters");
            }
            catch (Exception ex)
            {
                failures.AppendLine("  EXCEPTION: " + ex);
            }
            finally
            {
                try
                {
                    Directory.Delete(directory, true);
                }
                catch (Exception)
                {
                }
            }

            if (failures.Length == 0)
            {
                Console.WriteLine("PASS: " + checks + " checks");
                return 0;
            }

            Console.WriteLine("FAIL: " + checks + " checks with errors");
            Console.Write(failures.ToString());
            return 1;
        }

        private static void Check(StringBuilder failures, ref int checks, bool condition, string description)
        {
            checks++;
            Console.WriteLine((condition ? "  ok   " : "  FAIL ") + description);
            if (!condition)
            {
                failures.AppendLine("  - " + description);
            }
        }
    }
}
