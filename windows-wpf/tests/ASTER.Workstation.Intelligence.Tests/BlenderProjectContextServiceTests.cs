using Xunit;
using ASTER.Workstation.App;

namespace ASTER.Workstation.Intelligence.Tests;

public sealed class BlenderProjectContextServiceTests
{
    [Fact]
    public void BuildContext_ListsBlendModelsAndTextureAssetsWithoutReadingTheirContents()
    {
        var root = CreateWorkspace();
        try
        {
            File.WriteAllText(Path.Combine(root, "Arena.blend"), "PRIVATE_BLEND_CONTENT");
            File.WriteAllText(Path.Combine(root, "Assets", "Button.fbx"), "PRIVATE_FBX_CONTENT");
            File.WriteAllText(Path.Combine(root, "Assets", "Albedo.png"), "PRIVATE_TEXTURE_CONTENT");
            File.WriteAllText(Path.Combine(root, "Assets", "scene_tools.py"), "PRIVATE_SCRIPT_CONTENT");

            var context = BlenderProjectContextService.BuildContext(root);

            Assert.Contains("BLENDER WORKSPACE", context);
            Assert.Contains("Arena.blend", context);
            Assert.Contains("Button.fbx", context);
            Assert.Contains("Albedo.png", context);
            Assert.Contains("scene_tools.py", context);
            Assert.DoesNotContain("PRIVATE_BLEND_CONTENT", context);
            Assert.DoesNotContain("PRIVATE_FBX_CONTENT", context);
            Assert.DoesNotContain("PRIVATE_TEXTURE_CONTENT", context);
            Assert.DoesNotContain("PRIVATE_SCRIPT_CONTENT", context);
            Assert.Contains("только перечислила имена и размеры файлов", context);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void BuildContext_ExcludesCacheAndVersionControlFolders()
    {
        var root = CreateWorkspace();
        try
        {
            Directory.CreateDirectory(Path.Combine(root, ".git"));
            Directory.CreateDirectory(Path.Combine(root, "__pycache__"));
            File.WriteAllText(Path.Combine(root, ".git", "hidden.blend"), "GIT_MARKER");
            File.WriteAllText(Path.Combine(root, "__pycache__", "hidden.py"), "CACHE_MARKER");
            File.WriteAllText(Path.Combine(root, "Visible.blend"), "visible");

            var context = BlenderProjectContextService.BuildContext(root);

            Assert.Contains("Visible.blend", context);
            Assert.DoesNotContain("GIT_MARKER", context);
            Assert.DoesNotContain("CACHE_MARKER", context);
            Assert.DoesNotContain("hidden.blend", context);
            Assert.DoesNotContain("hidden.py", context);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string CreateWorkspace()
    {
        var root = Path.Combine(Path.GetTempPath(), "aster-blender-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "Assets"));
        return root;
    }
}
