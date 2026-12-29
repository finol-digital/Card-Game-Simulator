/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System;
using System.Collections.Generic;
using System.Linq;
using JetBrains.Annotations;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
#if UNITY_6000_0_OR_NEWER
using UnityEditor.Build.Profile;
#endif

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("EditMode")]
// The version that Unity gives assemblies by default
[assembly: System.Reflection.AssemblyVersion("0.0.0.0")]

namespace Cgs.Editor
{
    internal static class BuildCgs
    {
        private static readonly string Eol = Environment.NewLine;

        private static readonly string[] Secrets =
            { "androidKeystorePass", "androidKeyaliasName", "androidKeyaliasPass" };

#if UNITY_6000_0_OR_NEWER
        [UsedImplicitly]
        public static void BuildWithProfile()
        {
            // Gather values from args
            var options = GetValidatedOptions();

            // Load build profile from Assets folder
            var buildProfile = AssetDatabase.LoadAssetAtPath<BuildProfile>(options["activeBuildProfile"]);

            if (options.ContainsKey("cgsDemo"))
                throw new BuildFailedException("Use BuildWithOptions for demo players.");
            CheckReleaseDefines(buildProfile.scriptingDefines);

            // Set it as active
            BuildProfile.SetActiveBuildProfile(buildProfile);
            DisableEngineDiagnostics();

            // Get all buildOptions from options
            var buildOptions = (from buildOptionString in Enum.GetNames(typeof(BuildOptions))
                    where options.ContainsKey(buildOptionString)
                    select (BuildOptions)Enum.Parse(typeof(BuildOptions), buildOptionString))
                .Aggregate(BuildOptions.None,
                    (current, buildOptionEnum) => current | buildOptionEnum);

            // Define BuildPlayerWithProfileOptions
            var buildPlayerWithProfileOptions = new BuildPlayerWithProfileOptions
            {
                buildProfile = buildProfile,
                locationPathName = options["customBuildPath"],
                options = buildOptions
            };

            var buildSummary = BuildPipeline.BuildPlayer(buildPlayerWithProfileOptions).summary;
            ReportSummary(buildSummary);
            ExitWithResult(buildSummary.result);
        }
#endif

        [UsedImplicitly]
        public static void BuildWithOptions()
        {
            // Gather values from args
            var options = GetValidatedOptions();

            // Set version for this build
            var version = options["buildVersion"];
            PlayerSettings.bundleVersion = version;
            PlayerSettings.macOS.buildNumber = version;
            var missingParts = 4 - version.Split(new[] { '.' }, StringSplitOptions.RemoveEmptyEntries).Length;
            PlayerSettings.WSA.packageVersion =
                new Version(version + string.Concat(Enumerable.Repeat(".0", Math.Max(0, missingParts))));

            // Apply build target
            var buildTarget = (BuildTarget) Enum.Parse(typeof(BuildTarget), options["buildTarget"]);
            // ReSharper disable once SwitchStatementMissingSomeEnumCasesNoDefault
            switch (buildTarget)
            {
                case BuildTarget.Android:
                {
                    PlayerSettings.Android.bundleVersionCode = int.Parse(options["androidVersionCode"]);
                    EditorUserBuildSettings.buildAppBundle = options["customBuildPath"].EndsWith(".aab");
                    if (options.TryGetValue("androidKeystoreName", out var keystoreName) &&
                        !string.IsNullOrEmpty(keystoreName))
                    {
                        PlayerSettings.Android.useCustomKeystore = true;
                        PlayerSettings.Android.keystoreName = keystoreName;
                    }

                    if (options.TryGetValue("androidKeystorePass", out var keystorePass) &&
                        !string.IsNullOrEmpty(keystorePass))
                        PlayerSettings.Android.keystorePass = keystorePass;
                    if (options.TryGetValue("androidKeyaliasName", out var keyaliasName) &&
                        !string.IsNullOrEmpty(keyaliasName))
                        PlayerSettings.Android.keyaliasName = keyaliasName;
                    if (options.TryGetValue("androidKeyaliasPass", out var keyaliasPass) &&
                        !string.IsNullOrEmpty(keyaliasPass))
                        PlayerSettings.Android.keyaliasPass = keyaliasPass;

                    if (options.TryGetValue("androidTargetSdkVersion", out var androidTargetSdkVersion) &&
                        !string.IsNullOrEmpty(androidTargetSdkVersion))
                    {
                        var targetSdkVersion = AndroidSdkVersions.AndroidApiLevelAuto;
                        try
                        {
                            targetSdkVersion =
                                (AndroidSdkVersions)Enum.Parse(typeof(AndroidSdkVersions), androidTargetSdkVersion);
                        }
                        catch
                        {
                            Debug.LogWarning(
                                "Failed to parse androidTargetSdkVersion! Fallback to AndroidApiLevelAuto");
                        }

                        PlayerSettings.Android.targetSdkVersion = targetSdkVersion;
                    }

                    break;
                }
                case BuildTarget.StandaloneWindows:
                case BuildTarget.StandaloneWindows64:
                    if (!options["customBuildPath"].EndsWith(".exe"))
                        options["customBuildPath"] += "/cgs.exe";
                    break;
                case BuildTarget.WSAPlayer:
                    EditorUserBuildSettings.wsaUWPBuildType = WSAUWPBuildType.XAML;
                    break;
#if UNITY_STANDALONE_OSX
                case BuildTarget.StandaloneOSX:
                    // The Mac App Store rejects an Apple silicon-only build while the app still supports Intel Macs
                    UnityEditor.OSXStandalone.UserBuildSettings.architecture =
                        OSArchitecture.x64ARM64;
                    break;
#endif
            }

            // Custom build
            DisableEngineDiagnostics();
            Build(buildTarget, options["customBuildPath"], options.ContainsKey("cgsDemo"));
        }

        private static void DisableEngineDiagnostics()
        {
#if UNITY_6000_7_OR_NEWER
            // Unity 6.7 moved diagnostics collection from the project to each build profile and enables it by
            // default; keep it off as the project-wide setting was before.
            UnityEditor.EngineDiagnostics.EngineDiagnosticsSettings.enabled = false;
#endif
        }

        private static Dictionary<string, string> GetValidatedOptions()
        {
            ParseCommandLineArguments(out var validatedOptions);

            if (!validatedOptions.TryGetValue("projectPath", out _))
            {
                Console.WriteLine("Missing argument -projectPath");
                EditorApplication.Exit(110);
            }

            if (validatedOptions.TryGetValue("buildTarget", out var buildTarget))
            {
                if (!Enum.IsDefined(typeof(BuildTarget), buildTarget ?? string.Empty))
                {
                    Console.WriteLine($"{buildTarget} is not a defined {nameof(BuildTarget)}");
                    EditorApplication.Exit(121);
                }
            }
            else if (!validatedOptions.TryGetValue("activeBuildProfile", out _))
            {
                Console.WriteLine("Missing argument -buildTarget or -activeBuildProfile");
                EditorApplication.Exit(120);
            }


            if (validatedOptions.TryGetValue("buildPath", out var buildPath))
                validatedOptions["customBuildPath"] = buildPath;

            if (validatedOptions.TryGetValue("customBuildPath", out _))
                return validatedOptions;

            Console.WriteLine("Missing argument -customBuildPath");
            EditorApplication.Exit(130);

            return validatedOptions;
        }

        private static void ParseCommandLineArguments(out Dictionary<string, string> providedArguments)
        {
            providedArguments = new Dictionary<string, string>();
            var args = Environment.GetCommandLineArgs();

            Console.WriteLine(
                $"{Eol}" +
                $"###########################{Eol}" +
                $"#    Parsing settings     #{Eol}" +
                $"###########################{Eol}" +
                $"{Eol}"
            );

            // Extract flags with optional values
            for (int current = 0, next = 1; current < args.Length; current++, next++)
            {
                // Parse flag
                var isFlag = args[current].StartsWith("-");
                if (!isFlag) continue;
                var flag = args[current].TrimStart('-');

                // Parse optional value
                var flagHasValue = next < args.Length && !args[next].StartsWith("-");
                var value = flagHasValue ? args[next].TrimStart('-') : "";
                var isSecret = Secrets.Contains(flag);
                var displayValue = isSecret ? "*HIDDEN*" : "\"" + value + "\"";

                // Assign
                Console.WriteLine($"Found flag \"{flag}\" with value {displayValue}.");
                providedArguments.Add(flag, value);
            }
        }

        internal static void CheckReleaseDefines(IEnumerable<string> defines)
        {
            if (defines != null && defines.Contains("CGS_DEMO"))
                throw new BuildFailedException("Remove CGS_DEMO from persistent settings. Use -cgsDemo instead.");
        }

        internal static string[] PlayerDefines(BuildTarget target, bool demo)
        {
            if (!demo)
                return Array.Empty<string>();
            if (target != BuildTarget.StandaloneLinux64 && target != BuildTarget.StandaloneOSX &&
                target != BuildTarget.StandaloneWindows64)
                throw new BuildFailedException("Demo capture requires a desktop player.");
            return new[] { "CGS_DEMO" };
        }

#if UNITY_EDITOR_OSX && !CGS_SINGLEGAME
        [MenuItem("CGS/Demo/Build macOS preview")]
        private static void BuildPreview()
        {
            const string output = "Builds/DemoLocal/Preview.app";
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneOSX)
                throw new BuildFailedException("Select the macOS target before building a demo preview.");
            var summary = BuildPlayer(BuildTarget.StandaloneOSX, output, true);
            if (summary.result != BuildResult.Succeeded)
                throw new BuildFailedException("Demo preview build failed.");
            Debug.Log("Built demo preview at " + output);
        }
#endif

        private static void Build(BuildTarget buildTarget, string filePath, bool demo)
        {
            var buildSummary = BuildPlayer(buildTarget, filePath, demo);
            ReportSummary(buildSummary);
            ExitWithResult(buildSummary.result);
        }

        private static BuildSummary BuildPlayer(BuildTarget buildTarget, string filePath, bool demo)
        {
            var scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(s => s.path).ToArray();
            var buildPlayerOptions = new BuildPlayerOptions
            {
                extraScriptingDefines = PlayerDefines(buildTarget, demo),
                scenes = scenes,
                target = buildTarget,
                locationPathName = filePath,
            };

            return BuildPipeline.BuildPlayer(buildPlayerOptions).summary;
        }

        private static void ReportSummary(BuildSummary summary)
        {
            Console.WriteLine(
                $"{Eol}" +
                $"###########################{Eol}" +
                $"#      Build results      #{Eol}" +
                $"###########################{Eol}" +
                $"{Eol}" +
                $"Duration: {summary.totalTime.ToString()}{Eol}" +
                $"Warnings: {summary.totalWarnings.ToString()}{Eol}" +
                $"Errors: {summary.totalErrors.ToString()}{Eol}" +
                $"Size: {summary.totalSize.ToString()} bytes{Eol}" +
                $"{Eol}"
            );
        }

        private static void ExitWithResult(BuildResult result)
        {
            switch (result)
            {
                case BuildResult.Succeeded:
                    Console.WriteLine("Build succeeded!");
                    EditorApplication.Exit(0);
                    break;
                case BuildResult.Failed:
                    Console.WriteLine("Build failed!");
                    EditorApplication.Exit(101);
                    break;
                case BuildResult.Cancelled:
                    Console.WriteLine("Build cancelled!");
                    EditorApplication.Exit(102);
                    break;
                case BuildResult.Unknown:
                default:
                    Console.WriteLine("Build result is unknown!");
                    EditorApplication.Exit(103);
                    break;
            }
        }
    }

    internal sealed class DemoBuildGuard : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            var target = NamedBuildTarget.FromBuildTargetGroup(report.summary.platformGroup);
            PlayerSettings.GetScriptingDefineSymbols(target, out var defines);
            BuildCgs.CheckReleaseDefines(defines);
            BuildCgs.CheckReleaseDefines(BuildProfile.GetActiveBuildProfile()?.scriptingDefines);
        }
    }
}
