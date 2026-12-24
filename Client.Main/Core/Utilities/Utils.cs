using System;
using System.IO;
using Client.Main.Objects;
using Client.Main.Objects.Effects;

namespace Client.Main.Core.Utilities
{
    public static class Utils
    {
        public static string GetActualPath(string path)
        {
            if (string.IsNullOrEmpty(path))
                return path;

            if (File.Exists(path) || Directory.Exists(path))
                return path;

            string resolved = ResolvePathCaseInsensitive(path);
            return resolved ?? path;
        }

        private static string ResolvePathCaseInsensitive(string path)
        {
            if (string.IsNullOrEmpty(path))
                return null;

            if (File.Exists(path) || Directory.Exists(path))
                return path;

            string directory = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(directory))
                return null;

            string resolvedDirectory = ResolvePathCaseInsensitive(directory);
            if (resolvedDirectory == null)
                return null;

            string targetName = Path.GetFileName(path);
            if (string.IsNullOrEmpty(targetName))
                return resolvedDirectory;

            try
            {
                foreach (var file in Directory.GetFiles(resolvedDirectory))
                {
                    if (string.Equals(Path.GetFileName(file), targetName, StringComparison.OrdinalIgnoreCase))
                        return file;
                }

                foreach (var dir in Directory.GetDirectories(resolvedDirectory))
                {
                    if (string.Equals(Path.GetFileName(dir), targetName, StringComparison.OrdinalIgnoreCase))
                        return dir;
                }
            }
            catch
            {
                // Ignore inaccessible directories (e.g. sandbox root probes on mobile)
            }

            return null;
        }
        public static SpriteObject GetEffectByCode(EffectType e)
        {
            switch (e)
            {
                case EffectType.Light:
                    return new LightEffect();
                case EffectType.TargetPosition1:
                    return new TargetPosition1();
                default:
                    throw new Exception("Effect code now exists");
            }
        }

    }
}