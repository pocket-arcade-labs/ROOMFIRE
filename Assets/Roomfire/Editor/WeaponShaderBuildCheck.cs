using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Roomfire.EditorTools
{
    /// <summary>
    /// The half of the weapon-shader fallback that the device cannot do (DECISIONS 65). A shader
    /// with compile errors keeps its name, and one whose errors are only in some variants keeps
    /// reporting isSupported, so the player cannot tell it is broken and would draw those weapons
    /// magenta or not at all. The editor can: before every player build this refuses to build while
    /// Roomfire/Weapon is missing, has errors or is unsupported and GameConfig.CustomWeaponShader is
    /// on. Fix the shader, or turn the switch off to ship on stock URP Lit (the runtime swaps every
    /// weapon material to a capped Lit copy). ShaderUtil reports the compile for the editor's own
    /// graphics API and any target compiles it has already run; errors that only appear when the
    /// player build compiles the Metal or GLES3 variants still fail the build in Unity's own step.
    /// </summary>
    public sealed class WeaponShaderBuildCheck : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        /// <summary>Why the weapon shader cannot be used, or null when it can.</summary>
        public static string Problem(Shader shader)
        {
            if (shader == null) return "is missing";
            if (ShaderUtil.ShaderHasError(shader))
            {
                foreach (var m in ShaderUtil.GetShaderMessages(shader))
                    if (m.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error)
                        return $"has compile errors ({m.platform}, line {m.line}: {m.message})";
                return "has compile errors";
            }
            if (!shader.isSupported) return "is not supported by the editor's graphics API";
            return null;
        }

        public void OnPreprocessBuild(BuildReport report)
        {
            var config = Resources.Load<GameConfig>(GameConfig.ResourcePath);
            bool custom = config == null || config.CustomWeaponShader;
            string problem = Problem(Shader.Find(RuntimeMaterials.WeaponShader));
            if (problem == null) return;
            string text = "[ROOMFIRE] " + RuntimeMaterials.WeaponShader + " " + problem + ".";
            if (!custom)
            {
                Debug.LogWarning(text + " GameConfig.CustomWeaponShader is off, so weapons draw with URP Lit.");
                return;
            }
            throw new BuildFailedException(text + " Fix the shader, or turn GameConfig.CustomWeaponShader off " +
                                           "to ship on stock URP Lit (ROOMFIRE > Setup Project then builds the weapon materials on Lit).");
        }
    }
}
