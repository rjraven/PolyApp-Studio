// Writes compiler errors and console errors into <project>/PolyAppLogs so they can be read without opening Unity's log.
// Lives in its own assembly so it still works when the main scripts fail to compile.
using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

namespace PolyAppLogger
{
    [InitializeOnLoad]
    static class PolyAppLog
    {
        static readonly string Dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "PolyAppLogs"));
        static readonly string CompileFile = Path.Combine(Dir, "compile.txt");
        static readonly string ConsoleFile = Path.Combine(Dir, "console.txt");
        static readonly StringBuilder pending = new StringBuilder();

        static PolyAppLog()
        {
            Directory.CreateDirectory(Dir);
            CompilationPipeline.compilationStarted += _ => { pending.Clear(); pending.AppendLine("Compilation started " + DateTime.Now.ToString("HH:mm:ss")); };
            CompilationPipeline.assemblyCompilationFinished += (asm, msgs) =>
            {
                int errs = 0;
                foreach (var m in msgs)
                {
                    if (m.type != CompilerMessageType.Error && m.type != CompilerMessageType.Warning) continue;
                    if (m.type == CompilerMessageType.Error) errs++;
                    pending.AppendLine((m.type == CompilerMessageType.Error ? "ERROR " : "warn  ") + m.file + "(" + m.line + "," + m.column + "): " + m.message);
                }
                pending.AppendLine("Assembly " + Path.GetFileName(asm) + ": " + errs + " errors");
            };
            CompilationPipeline.compilationFinished += _ =>
            {
                pending.AppendLine("Compilation finished " + DateTime.Now.ToString("HH:mm:ss"));
                try { File.WriteAllText(CompileFile, pending.ToString()); } catch { }
            };
            Application.logMessageReceivedThreaded += (msg, stack, type) =>
            {
                if (type == LogType.Log && !msg.StartsWith("[PolyApp]")) return;
                try
                {
                    File.AppendAllText(ConsoleFile, DateTime.Now.ToString("HH:mm:ss") + " " + type + ": " + msg + (type == LogType.Exception || type == LogType.Error ? "\n" + stack : "") + "\n");
                }
                catch { }
            };
            try { File.AppendAllText(ConsoleFile, "---- editor loaded " + DateTime.Now.ToString("HH:mm:ss") + " ----\n"); } catch { }
        }

        [MenuItem("PolyApp/Write Compile Log")]
        static void Recompile() { CompilationPipeline.RequestScriptCompilation(); }
    }
}
