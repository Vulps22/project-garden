using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace Vulps.GrowAGarden.EditorTools
{
    /// <summary>
    /// When Somnium's uploader logs that an upload finished: tags HEAD with the uploaded number (main/build-n or
    /// playtest/build-n by checked-out branch), moves live/main or live/playtest to it and pushes the tags, then raises
    /// BuildNumber.Value by one and commits only BuildNumber.cs. The tag is always made, whatever the tree state: it is
    /// annotated, and its message lists any uncommitted paths the upload held beyond HEAD (docs/multitasking.md → Build number).
    /// </summary>
    [InitializeOnLoad]
    public static class BuildNumberBump
    {
        private const string UPLOAD_DONE = "[Build & Upload]: Build and upload complete.";
        private const string BUILD_NUMBER_PATH = "Assets/#User/Community Modules/Scripts/GrowAGarden/BuildNumber.cs";
        private static readonly Regex ValueLine = new Regex(@"public const int Value = (\d+);");
        private static readonly string ProjectRoot = Path.GetDirectoryName(Application.dataPath);

        static BuildNumberBump() => Application.logMessageReceived += OnLog;

        private static void OnLog(string message, string stackTrace, LogType type)
        {
            if (!message.StartsWith(UPLOAD_DONE)) return;
            EditorApplication.delayCall += AfterUpload;   // after the uploader has finished logging, never mid-upload
        }

        private static void AfterUpload()
        {
            string text = File.ReadAllText(BUILD_NUMBER_PATH);
            Match match = ValueLine.Match(text);
            if (!match.Success)
            {
                Logger.Warn($"AfterUpload() — no Value line in {BUILD_NUMBER_PATH}; tag and raise it by hand");
                return;
            }
            int uploaded = int.Parse(match.Groups[1].Value);

            TagUpload(uploaded);

            int next = uploaded + 1;
            File.WriteAllText(BUILD_NUMBER_PATH, ValueLine.Replace(text, $"public const int Value = {next};", 1));
            AssetDatabase.ImportAsset(BUILD_NUMBER_PATH);
            (int code, string output) = Git($"commit -m \"chore(build): {next}\" -- \"{BUILD_NUMBER_PATH}\"");
            if (code == 0) Logger.Info($"AfterUpload() — BuildNumber.Value raised to {next} and committed");
            else Logger.Warn($"AfterUpload() — BuildNumber.Value raised to {next} but the commit failed: {output}");
        }

        private static void TagUpload(int uploaded)
        {
            (int branchCode, string branch) = Git("rev-parse --abbrev-ref HEAD");
            if (branchCode != 0 || (branch != "main" && branch != "playtest"))
            {
                Logger.Warn($"TagUpload() — build {uploaded} uploaded from '{branch}', not main or playtest; not tagged");
                return;
            }

            (int statusCode, string status) = Git("status --porcelain");
            string message = $"Build {uploaded} uploaded from {branch}.";
            if (statusCode != 0) message += $"\n\nTree state unknown at upload: {status}";
            else if (status.Length > 0) message += $"\n\nUncommitted at upload, beyond HEAD:\n{status}";

            string tag = $"{branch}/build-{uploaded}";
            string live = $"live/{branch}";
            string messagePath = FileUtil.GetUniqueTempPathInProject();
            File.WriteAllText(messagePath, message + "\n");
            (int tagCode, string tagOutput) = Git($"tag -a {tag} -F \"{messagePath}\"");
            if (tagCode == 0) Git($"tag -f -a {live} -F \"{messagePath}\"");
            File.Delete(messagePath);
            if (tagCode != 0)
            {
                Logger.Warn($"TagUpload() — could not tag {tag}: {tagOutput}");
                return;
            }
            Logger.Info($"TagUpload() — tagged {tag} and moved {live}; pushing\n{message}");

            Task.Run(() =>
            {
                (int pushCode, string pushOutput) = Git($"push origin refs/tags/{tag} +refs/tags/{live}");
                if (pushCode == 0) Logger.Info($"TagUpload() — pushed {tag} and {live}");
                else Logger.Warn($"TagUpload() — push of {tag} and {live} failed; push them by hand: {pushOutput}");
            });
        }

        private static (int code, string output) Git(string arguments)
        {
            var start = new ProcessStartInfo("git", arguments)
            {
                WorkingDirectory = ProjectRoot,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            start.EnvironmentVariables["GIT_TERMINAL_PROMPT"] = "0";
            using Process process = Process.Start(start);
            Task<string> stdout = process.StandardOutput.ReadToEndAsync();
            Task<string> stderr = process.StandardError.ReadToEndAsync();
            process.WaitForExit();
            return (process.ExitCode, (stdout.Result + stderr.Result).Trim());
        }
    }
}
