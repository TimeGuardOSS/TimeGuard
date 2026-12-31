using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using TimeGuard.Core;

namespace TimeGuard.Architecture.Tests;

public sealed class ArchitectureTests
{
    private static readonly IReadOnlyDictionary<string, string[]> ExpectedReferences =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["TimeGuard.Core"] = [],
            ["TimeGuard.Ipc"] = ["TimeGuard.Core"],
            ["TimeGuard.Windows"] = [],
            ["TimeGuard.Agent"] = ["TimeGuard.Core", "TimeGuard.Ipc"],
            ["TimeGuard.Agent.Interop"] = ["TimeGuard.Core", "TimeGuard.Agent", "TimeGuard.Windows"],
            ["TimeGuard.App.Core"] = ["TimeGuard.Core", "TimeGuard.Ipc", "TimeGuard.Agent"],
            ["TimeGuard.App"] =
            [
                "TimeGuard.Core",
                "TimeGuard.Ipc",
                "TimeGuard.Agent",
                "TimeGuard.Agent.Interop",
                "TimeGuard.App.Core",
            ],
            ["TimeGuard.Cli"] = ["TimeGuard.Core", "TimeGuard.Ipc"],
            ["TimeGuard.Service"] = ["TimeGuard.Core", "TimeGuard.Ipc", "TimeGuard.Windows"],
            ["TimeGuard.Setup.Core"] = [],
            ["TimeGuard.Setup.Interop"] = ["TimeGuard.Setup.Core", "TimeGuard.Ipc"],
            ["TimeGuard.Setup"] = ["TimeGuard.Setup.Core", "TimeGuard.Setup.Interop"],
            ["TimeGuard.Uninstaller"] = ["TimeGuard.Setup.Core", "TimeGuard.Setup.Interop"],
        };

    private static readonly Regex ForbiddenCoreApi = new(
        @"\b(File|Directory|FileStream|FileInfo|DirectoryInfo|StreamWriter|StreamReader|FileSystemWatcher|HttpClient|Socket|Registry|RegistryKey|DllImport|LibraryImport|Marshal|WindowsIdentity|ServiceController)\b" +
        @"|\bSystem\.(IO|Windows|Drawing|Net|Runtime\.InteropServices)\b" +
        @"|\bMicrosoft\.Win32\b",
        RegexOptions.Compiled);

    [Fact]
    public void Project_references_match_directed_dependency_graph()
    {
        var root = FindRepositoryRoot();
        var srcProjects = Directory
            .EnumerateFiles(Path.Combine(root, "src"), "*.csproj", SearchOption.AllDirectories)
            .Select(Path.GetFileNameWithoutExtension)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            ExpectedReferences.Keys.OrderBy(name => name, StringComparer.Ordinal).ToArray(),
            srcProjects);

        foreach (var (project, expected) in ExpectedReferences)
        {
            var actual = ReadProjectReferences(root, project);
            Assert.Equal(
                expected.OrderBy(name => name, StringComparer.Ordinal).ToArray(),
                actual.OrderBy(name => name, StringComparer.Ordinal).ToArray());
        }
    }

    [Fact]
    public void Dependency_graph_has_no_cycles()
    {
        var root = FindRepositoryRoot();
        var graph = ExpectedReferences.Keys.ToDictionary(
            project => project,
            project => ReadProjectReferences(root, project),
            StringComparer.Ordinal);

        var visiting = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);

        void Visit(string project)
        {
            if (visited.Contains(project))
            {
                return;
            }

            Assert.True(visiting.Add(project), $"Цикл зависимостей через {project}.");
            foreach (var reference in graph[project])
            {
                Visit(reference);
            }

            visiting.Remove(project);
            visited.Add(project);
        }

        foreach (var project in graph.Keys)
        {
            Visit(project);
        }
    }

    [Fact]
    public void Core_has_no_project_references_and_does_not_use_io_or_windows_api()
    {
        var root = FindRepositoryRoot();
        Assert.Empty(ReadProjectReferences(root, "TimeGuard.Core"));

        var coreDirectory = Path.Combine(root, "src", "TimeGuard.Core");
        foreach (var file in Directory.EnumerateFiles(coreDirectory, "*.cs", SearchOption.AllDirectories)
                     .Where(file => !file.Contains(
                         $"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}",
                         StringComparison.OrdinalIgnoreCase)
                         && !file.Contains(
                             $"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}",
                             StringComparison.OrdinalIgnoreCase)))
        {
            var code = StripCommentsAndStrings(File.ReadAllText(file));
            var match = ForbiddenCoreApi.Match(code);
            Assert.False(
                match.Success,
                $"{Path.GetRelativePath(root, file)}: запрещённое API ядра «{match.Value}».");
        }
    }

    [Fact]
    public void Core_assembly_has_no_pinvoke_or_forbidden_member_types()
    {
        var assembly = typeof(TimeGuardSettings).Assembly;
        var forbiddenNamespaces = new[]
        {
            "System.IO",
            "System.Windows",
            "Microsoft.Win32",
            "System.Runtime.InteropServices",
            "System.Drawing",
            "System.Net",
            "System.Diagnostics",
            "System.Security.Principal",
        };

        foreach (var type in assembly.GetTypes())
        {
            Assert.False(
                forbiddenNamespaces.Any(ns => IsNamespace(type.Namespace, ns)),
                $"Запрещённый тип в ядре: {type.FullName}.");

            foreach (var method in type.GetMethods(
                         BindingFlags.Public
                         | BindingFlags.NonPublic
                         | BindingFlags.Instance
                         | BindingFlags.Static
                         | BindingFlags.DeclaredOnly))
            {
                var attributes = method.GetCustomAttributesData()
                    .Select(attribute => attribute.AttributeType.FullName)
                    .ToArray();
                Assert.DoesNotContain(
                    "System.Runtime.InteropServices.DllImportAttribute",
                    attributes);
                Assert.DoesNotContain(
                    "System.Runtime.InteropServices.LibraryImportAttribute",
                    attributes);
                AssertTypeAllowed(method.ReturnType, type, forbiddenNamespaces);
                foreach (var parameter in method.GetParameters())
                {
                    AssertTypeAllowed(parameter.ParameterType, type, forbiddenNamespaces);
                }
            }

            foreach (var field in type.GetFields(
                         BindingFlags.Public
                         | BindingFlags.NonPublic
                         | BindingFlags.Instance
                         | BindingFlags.Static
                         | BindingFlags.DeclaredOnly))
            {
                AssertTypeAllowed(field.FieldType, type, forbiddenNamespaces);
            }

            foreach (var property in type.GetProperties(
                         BindingFlags.Public
                         | BindingFlags.NonPublic
                         | BindingFlags.Instance
                         | BindingFlags.Static
                         | BindingFlags.DeclaredOnly))
            {
                AssertTypeAllowed(property.PropertyType, type, forbiddenNamespaces);
            }

            AssertTypeAllowed(type.BaseType, type, forbiddenNamespaces);
            foreach (var implemented in type.GetInterfaces())
            {
                AssertTypeAllowed(implemented, type, forbiddenNamespaces);
            }
        }
    }

    private static void AssertTypeAllowed(
        Type? candidate,
        Type owner,
        IReadOnlyList<string> forbiddenNamespaces)
    {
        if (candidate is null)
        {
            return;
        }

        if (candidate.IsGenericType)
        {
            foreach (var argument in candidate.GetGenericArguments())
            {
                AssertTypeAllowed(argument, owner, forbiddenNamespaces);
            }
        }

        if (candidate.IsArray)
        {
            AssertTypeAllowed(candidate.GetElementType(), owner, forbiddenNamespaces);
        }

        Assert.False(
            forbiddenNamespaces.Any(ns => IsNamespace(candidate.Namespace, ns)),
            $"Тип {owner.FullName} использует запрещённый тип {candidate.FullName}.");
    }

    private static bool IsNamespace(string? name, string forbidden) =>
        name is not null
        && (string.Equals(name, forbidden, StringComparison.Ordinal)
            || name.StartsWith(forbidden + ".", StringComparison.Ordinal));

    private static string[] ReadProjectReferences(string root, string projectName)
    {
        var path = Path.Combine(root, "src", projectName, projectName + ".csproj");
        Assert.True(File.Exists(path), $"Не найден проект {path}.");
        var document = XDocument.Load(path);
        return document
            .Descendants()
            .Where(element => element.Name.LocalName == "ProjectReference")
            .Select(element => element.Attribute("Include")?.Value)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => Path.GetFileNameWithoutExtension(value!.Replace('\\', '/')))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "TimeGuard.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Не найден корень репозитория TimeGuard (TimeGuard.sln).");
    }

    private static string StripCommentsAndStrings(string source)
    {
        var result = new StringBuilder(source.Length);
        var index = 0;
        while (index < source.Length)
        {
            if (index + 1 < source.Length && source[index] == '/' && source[index + 1] == '/')
            {
                index += 2;
                while (index < source.Length && source[index] != '\n')
                {
                    index++;
                }

                continue;
            }

            if (index + 1 < source.Length && source[index] == '/' && source[index + 1] == '*')
            {
                index += 2;
                while (index + 1 < source.Length && !(source[index] == '*' && source[index + 1] == '/'))
                {
                    index++;
                }

                index = Math.Min(source.Length, index + 2);
                continue;
            }

            if (index + 2 < source.Length
                && source[index] == '"' && source[index + 1] == '"' && source[index + 2] == '"')
            {
                index += 3;
                while (index + 2 < source.Length
                       && !(source[index] == '"' && source[index + 1] == '"' && source[index + 2] == '"'))
                {
                    index++;
                }

                index = Math.Min(source.Length, index + 3);
                continue;
            }

            if (source[index] == '@' && index + 1 < source.Length && source[index + 1] == '"')
            {
                index += 2;
                while (index < source.Length)
                {
                    if (source[index] == '"')
                    {
                        if (index + 1 < source.Length && source[index + 1] == '"')
                        {
                            index += 2;
                            continue;
                        }

                        index++;
                        break;
                    }

                    index++;
                }

                continue;
            }

            if (source[index] == '"' || source[index] == '\'')
            {
                var quote = source[index];
                index++;
                while (index < source.Length)
                {
                    if (source[index] == '\\')
                    {
                        index += 2;
                        continue;
                    }

                    if (source[index] == quote)
                    {
                        index++;
                        break;
                    }

                    index++;
                }

                continue;
            }

            result.Append(source[index]);
            index++;
        }

        return result.ToString();
    }
}
