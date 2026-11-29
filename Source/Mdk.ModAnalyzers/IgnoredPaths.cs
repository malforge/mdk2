// Mdk.ModAnalyzers
//
// Copyright 2023-2026 The MDK² Authors

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.Extensions.FileSystemGlobbing;

namespace Mdk2.ModAnalyzers
{
    /// <summary>
    ///     The files a mod project leaves out of the packed mod, read from mdk.ini, mdk.local.ini or the Mdk-IgnorePaths property.
    /// </summary>
    sealed class IgnoredPaths
    {
        // Set on every Compile item by build/Mal.MDK2.ModAnalyzers.props. Source generator output has no Compile item.
        const string ProjectFileMetadata = "build_metadata.compile.mdkprojectfile";

        readonly Matcher _matcher;
        readonly string _projectDir;
        readonly AnalyzerConfigOptionsProvider _optionsProvider;
        readonly bool _marksProjectFiles;

        IgnoredPaths(Matcher matcher, string projectDir, AnalyzerConfigOptionsProvider optionsProvider, bool marksProjectFiles)
        {
            _matcher = matcher;
            _projectDir = projectDir;
            _optionsProvider = optionsProvider;
            _marksProjectFiles = marksProjectFiles;
        }

        /// <summary>
        ///     Reads the ignore patterns of the project <paramref name="compilation" /> is built from.
        /// </summary>
        public static IgnoredPaths Load(AnalyzerOptions options, Compilation compilation, CancellationToken cancellationToken)
        {
            var provider = options.AnalyzerConfigOptionsProvider;
            // A build without the props marks no file, and then every file is matched by its path alone.
            var marksProjectFiles = compilation.SyntaxTrees.Any(tree => provider.GetOptions(tree).TryGetValue(ProjectFileMetadata, out _));

            options.AnalyzerConfigOptionsProvider.GlobalOptions.TryGetValue("build_property.projectdir", out var projectDir);
            var fullProjectDir = Path.GetFullPath(string.IsNullOrEmpty(projectDir) ? "." : projectDir);
            // With the separator, a sibling folder whose name starts with the project's is not taken for part of it.
            if (fullProjectDir[fullProjectDir.Length - 1] != Path.DirectorySeparatorChar && fullProjectDir[fullProjectDir.Length - 1] != Path.AltDirectorySeparatorChar)
                fullProjectDir += Path.DirectorySeparatorChar;

            // The packer reads only the ini patterns, so the Mdk-IgnorePaths property counts only when there are none.
            var ignorePaths = ReadIgnoresFromIni(options.AdditionalFiles, cancellationToken);
            if (string.IsNullOrEmpty(ignorePaths))
                options.AnalyzerConfigOptionsProvider.GlobalOptions.TryGetValue("build_property.mdk-ignorepaths", out ignorePaths);

            if (string.IsNullOrEmpty(ignorePaths))
                return new IgnoredPaths(null, fullProjectDir, provider, marksProjectFiles);

            var matcher = new Matcher();
            foreach (var path in ignorePaths.Split(new[] { '|', ';', ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    // Matcher expects patterns relative to the project directory, not full paths.
                    matcher.AddInclude(path.Trim());
                }
                catch
                {
                    // A malformed pattern ignores nothing.
                }
            }

            return new IgnoredPaths(matcher, fullProjectDir, provider, marksProjectFiles);
        }

        /// <summary>
        ///     Returns true if the file of <paramref name="tree" /> is left out of the packed mod.
        /// </summary>
        public bool IsIgnored(SyntaxTree tree)
        {
            var filePath = tree.FilePath;
            var fileName = Path.GetFileName(filePath);

            if (string.IsNullOrWhiteSpace(fileName))
                return true;

            if (fileName.Contains(".NETFramework,Version="))
                return true;

            if (fileName.EndsWith(".debug", StringComparison.CurrentCultureIgnoreCase))
                return true;

            if (fileName.IndexOf(".debug.", StringComparison.CurrentCultureIgnoreCase) >= 0)
                return true;

            if (_matcher == null)
                return false;

            // The packer matches source generator output at MdkGenerated/<hint name> in the project directory (Mdk.CommandLine,
            // PrevalidateAndLoadFromProjectJob), while a build places it under obj and the IDE may give it a relative path.
            if (!Path.IsPathRooted(filePath) || (_marksProjectFiles && !_optionsProvider.GetOptions(tree).TryGetValue(ProjectFileMetadata, out _)))
                return _matcher.Match("MdkGenerated/" + fileName).HasMatches;

            // Patterns are relative to the project directory, so a file outside it matches none, as in the packer
            // (Mdk.CommandLine, FileFilter). The compiler and MSBuild may spell the directory in different case.
            if (!filePath.StartsWith(_projectDir, StringComparison.OrdinalIgnoreCase))
                return false;
            var relativePath = filePath.Substring(_projectDir.Length).Replace('\\', '/');
            return _matcher.Match(relativePath).HasMatches;
        }

        static string ReadIgnoresFromIni(ImmutableArray<AdditionalText> additionalFiles, CancellationToken cancellationToken)
        {
            var ignoresList = new List<string>();

            var iniFiles = additionalFiles.Where(file =>
                file.Path.EndsWith(".ini", StringComparison.OrdinalIgnoreCase)).ToList();

            if (!iniFiles.Any())
                return null;

            // Local ini first, then the main ini, matching Parameters.ParseAndLoadConfigs in Mdk.CommandLine.
            var localIni = iniFiles.FirstOrDefault(f => f.Path.IndexOf(".local.ini", StringComparison.OrdinalIgnoreCase) >= 0);
            var mainIni = iniFiles.FirstOrDefault(f =>
                f.Path.EndsWith("mdk.ini", StringComparison.OrdinalIgnoreCase) ||
                (f.Path.EndsWith(".mdk.ini", StringComparison.OrdinalIgnoreCase) && f.Path.IndexOf(".local.ini", StringComparison.OrdinalIgnoreCase) < 0));

            ReadIgnores(localIni, ignoresList, cancellationToken);
            ReadIgnores(mainIni, ignoresList, cancellationToken);

            return ignoresList.Any() ? string.Join(";", ignoresList.Distinct()) : null;
        }

        static void ReadIgnores(AdditionalText iniFile, List<string> ignoresList, CancellationToken cancellationToken)
        {
            if (iniFile == null)
                return;

            var content = iniFile.GetText(cancellationToken)?.ToString();
            if (string.IsNullOrWhiteSpace(content))
                return;

            var lines = content.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            var inMdkSection = false;
            string ignoresValue = null;

            foreach (var line in lines)
            {
                var trimmed = line.Trim();
                if (trimmed.StartsWith("["))
                {
                    inMdkSection = trimmed.Equals("[mdk]", StringComparison.OrdinalIgnoreCase);
                    continue;
                }

                // A key given twice keeps its last value, as in Mdk.CommandLine's Ini.
                var equals = trimmed.IndexOf('=');
                if (inMdkSection && equals > 0 && trimmed.Substring(0, equals).Trim().Equals("ignores", StringComparison.OrdinalIgnoreCase))
                    ignoresValue = trimmed.Substring(equals + 1);
            }

            if (ignoresValue != null)
                ignoresList.AddRange(ignoresValue.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim()));
        }
    }
}
