using System;
using System.IO;
using System.Linq;
using sharpRPA.Core.Services;

namespace sharpRPA.Avalonia
{
    /// <summary>
    /// Headless smoke mode: proves the ScriptCatalog + ScriptRunManager loop works on
    /// this OS without opening a window. Usage: --smoke [scriptDirectory]
    /// </summary>
    internal static class SpikeSmoke
    {
        public static int Run(string[] args)
        {
            var dir = args.Length >= 2
                ? args[1]
                : Path.Combine(Directory.GetCurrentDirectory(), "sharpRPA", "Script Sample Files");

            Console.WriteLine("spike smoke: directory = " + dir);

            if (!Directory.Exists(dir))
            {
                Console.WriteLine("FAIL: directory not found");
                return 2;
            }

            var catalog = new ScriptCatalog(dir);
            var scripts = catalog.ListScripts();
            Console.WriteLine("scripts found: " + scripts.Count);

            var runs = new ScriptRunManager();
            int ran = 0, failed = 0, skipped = 0;

            foreach (var summary in scripts)
            {
                var validation = catalog.ValidateScript(summary.Path);
                if (!validation.IsValid)
                {
                    Console.WriteLine("SKIP " + summary.Name + " (parse/validate: " + validation.Errors[0] + ")");
                    skipped++;
                    continue;
                }

                var detail = catalog.GetScript(summary.Path);
                Console.WriteLine("RUN  " + summary.Name + " (" + detail.Commands.Count + " commands)");

                try
                {
                    var info = runs.Start(summary.Path, timeoutSeconds: 60);
                    if (!runs.WaitForCompletion(info.Id, TimeSpan.FromSeconds(70)))
                    {
                        Console.WriteLine("FAIL " + summary.Name + ": timed out waiting for completion");
                        failed++;
                        continue;
                    }

                    var done = runs.Get(info.Id);
                    Console.WriteLine("     status=" + done.Status +
                                      (string.IsNullOrEmpty(done.Error) ? "" : " error=" + done.Error));
                    foreach (var line in done.Log.Skip(Math.Max(0, done.Log.Count - 5)))
                    {
                        Console.WriteLine("     | " + line);
                    }

                    if (done.Status == "Succeeded")
                    {
                        ran++;
                    }
                    else
                    {
                        failed++;
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine("FAIL " + summary.Name + ": " + ex.Message);
                    failed++;
                }
            }

            Console.WriteLine("result: succeeded=" + ran + " failed=" + failed + " skipped=" + skipped);
            return ran > 0 && failed == 0 ? 0 : 1;
        }
    }
}
