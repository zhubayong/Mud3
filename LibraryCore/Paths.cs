using System;
using System.IO;

namespace Library
{
    /// <summary>
    /// 客户端里的大量资源路径是按 Windows 习惯写死的（".\Data\Interface.Zl"、"Data\Map Data\Tilesc.Zl"）。
    /// 在 Windows 上反斜杠是分隔符，在 Android/Linux 上它只是普通文件名字符，
    /// 直接 File.Open 会去找一个名为 ".\Data\Interface.Zl" 的文件而失败。
    ///
    /// 统一在“进入文件系统之前”调用 ToLocal()：Windows 原样返回，类 Unix 系统把 \ 换成 /。
    /// 这样同一份源码在两端都能用，不需要在 Android 上额外复制一份带反斜杠文件名的镜像。
    /// </summary>
    public static class Paths
    {
        /// <summary>当前平台的目录分隔符是否为 '/'（Android/Linux/macOS）。</summary>
        public static bool IsUnixStyle => Path.DirectorySeparatorChar == '/';

        /// <summary>把 Windows 风格路径转换为当前平台可用的路径（Windows 上不做任何改动）。</summary>
        public static string ToLocal(string path)
        {
            if (string.IsNullOrEmpty(path) || !IsUnixStyle)
                return path;

            string local = path.Replace('\\', '/');

            // ".\Data\x" -> "./Data/x"；开头的 "./" 可以保留，Path 相关 API 都能正确处理
            while (local.StartsWith("././", StringComparison.Ordinal))
                local = local.Substring(2);

            return local;
        }
    }
}
