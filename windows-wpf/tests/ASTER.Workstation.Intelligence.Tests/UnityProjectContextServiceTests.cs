using Xunit;
using ASTER.Workstation.App;

namespace ASTER.Workstation.Intelligence.Tests;

public sealed class UnityProjectContextServiceTests
{
    [Fact]
    public void BuildContext_RecognizesUnityProjectAndIncludesUsefulReadOnlyContext()
    {
        var root = CreateUnityProject();
        try
        {
            File.WriteAllText(Path.Combine(root, "ProjectSettings", "ProjectVersion.txt"),
                "m_EditorVersion: 2022.3.18f1\n");
            File.WriteAllText(Path.Combine(root, "Packages", "manifest.json"),
                """{"dependencies":{"com.unity.inputsystem":"1.7.0","com.unity.textmeshpro":"3.0.6"}}""");
            File.WriteAllText(Path.Combine(root, "Assets", "Scripts", "PlayerController.cs"),
                "public sealed class PlayerController { public void Move() { } }");
            File.WriteAllText(Path.Combine(root, "Assets", "Scenes", "MainMenu.unity"), "%YAML 1.1");

            var context = UnityProjectContextService.BuildContext(root);

            Assert.Contains("АКТИВНЫЙ UNITY-ПРОЕКТ", context);
            Assert.Contains("2022.3.18f1", context);
            Assert.Contains("com.unity.inputsystem: 1.7.0", context);
            Assert.Contains("Assets" + Path.DirectorySeparatorChar + "Scenes" + Path.DirectorySeparatorChar + "MainMenu.unity", context);
            Assert.Contains("class PlayerController", context);
            Assert.Contains("файлы не изменялись", context, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void BuildContext_ExcludesGeneratedAndVersionControlFolders()
    {
        var root = CreateUnityProject();
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "Assets", "Library"));
            Directory.CreateDirectory(Path.Combine(root, "Assets", ".git"));
            File.WriteAllText(Path.Combine(root, "Assets", "Library", "Generated.cs"), "SECRET_GENERATED_MARKER");
            File.WriteAllText(Path.Combine(root, "Assets", ".git", "Internal.cs"), "SECRET_GIT_MARKER");
            File.WriteAllText(Path.Combine(root, "Assets", "Scripts", "Safe.cs"), "public class Safe { }");

            var context = UnityProjectContextService.BuildContext(root);

            Assert.Contains("class Safe", context);
            Assert.DoesNotContain("SECRET_GENERATED_MARKER", context);
            Assert.DoesNotContain("SECRET_GIT_MARKER", context);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void BuildContext_RedactsCredentialLikeValuesFromScripts()
    {
        var root = CreateUnityProject();
        try
        {
            File.WriteAllText(Path.Combine(root, "Assets", "Scripts", "Config.cs"),
                "public class Config { string apiKey = \"supersecretvalue-123\"; string auth = \"Bearer abc.def.ghi\"; }");

            var context = UnityProjectContextService.BuildContext(root);

            Assert.DoesNotContain("supersecretvalue-123", context);
            Assert.DoesNotContain("abc.def.ghi", context);
            Assert.Contains("[REDACTED]", context);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void BuildContext_RejectsFolderWithoutUnityMarkers()
    {
        var root = Path.Combine(Path.GetTempPath(), "aster-unity-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var context = UnityProjectContextService.BuildContext(root);
            Assert.Contains("не распознана как корень Unity-проекта", context);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string CreateUnityProject()
    {
        var root = Path.Combine(Path.GetTempPath(), "aster-unity-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "Assets", "Scripts"));
        Directory.CreateDirectory(Path.Combine(root, "Assets", "Scenes"));
        Directory.CreateDirectory(Path.Combine(root, "ProjectSettings"));
        Directory.CreateDirectory(Path.Combine(root, "Packages"));
        return root;
    }
}
