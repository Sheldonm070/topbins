#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEngine;

// Automatically sets up imported files so you do not have to change settings by hand:
//   Assets/Characters*   (character models)      -> Humanoid rig
//   Assets/Animations*   (animation-only files)  -> Humanoid rig, clips named after the file, in place
//   Assets/Sounds        (audio)                 -> compressed so the build stays small
public class MixamoImportSettings : AssetPostprocessor
{
    // bump this number to make Unity re-import everything with new rules
    public override uint GetVersion() { return 5; }

    static bool IsCharacterOrAnimation(string path)
    {
        return path.StartsWith("Assets/Characters") || path.StartsWith("Assets/Animations");
    }

    void OnPreprocessModel()
    {
        string path = assetPath.Replace('\\', '/');
        if (!IsCharacterOrAnimation(path)) return;

        ModelImporter importer = (ModelImporter)assetImporter;
        importer.animationType = ModelImporterAnimationType.Human;
        importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;

        // animation-only files do not need their own materials
        if (path.StartsWith("Assets/Animations")) importer.materialImportMode = ModelImporterMaterialImportMode.None;
    }

    void OnPreprocessAnimation()
    {
        string path = assetPath.Replace('\\', '/');
        if (!IsCharacterOrAnimation(path)) return;

        ModelImporter importer = (ModelImporter)assetImporter;
        string fileName = Path.GetFileNameWithoutExtension(path);
        string lower = fileName.ToLower();
        bool loops = lower.Contains("idle") || lower.Contains("loop") || lower.Contains("walk") || lower.Contains("cheer") || lower.Contains("clap");

        ModelImporterClipAnimation[] clips = importer.defaultClipAnimations;
        if (clips == null || clips.Length == 0) return;
        foreach (ModelImporterClipAnimation clip in clips)
        {
            // Mixamo names every clip "mixamo.com", so name it after the file instead
            if (clips.Length == 1) clip.name = fileName;
            clip.loopTime = loops;
            clip.lockRootRotation = true;
            clip.lockRootHeightY = true;
            // walk cycles: keep the forward movement OUT of the pose (the game moves the player itself),
            // otherwise the body slides forward and snaps back every loop
            clip.lockRootPositionXZ = !lower.Contains("walk");
        }
        importer.clipAnimations = clips;
    }

    void OnPreprocessAudio()
    {
        string path = assetPath.Replace('\\', '/');
        if (!path.StartsWith("Assets/Sounds")) return;

        AudioImporter importer = (AudioImporter)assetImporter;
        bool crowd = Path.GetFileNameWithoutExtension(path).ToLower().Contains("cheer");

        AudioImporterSampleSettings settings = importer.defaultSampleSettings;
        settings.compressionFormat = AudioCompressionFormat.Vorbis;
        settings.quality = crowd ? 0.4f : 0.7f;
        settings.loadType = crowd ? AudioClipLoadType.CompressedInMemory : AudioClipLoadType.DecompressOnLoad;
        importer.defaultSampleSettings = settings;
        importer.forceToMono = !crowd;   // short effects in mono; crowd stays stereo
    }
}
#endif
