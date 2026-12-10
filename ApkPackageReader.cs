using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace UosAdb
{
    /// <summary>
    /// 从 APK 的 AndroidManifest.xml（二进制 XML）中读取 package 属性。
    /// 仅用于安装后自动回填包名，解析失败时返回 null，不影响安装流程。
    /// </summary>
    internal static class ApkPackageReader
    {
        public static string TryReadPackage(string apkPath)
        {
            try
            {
                using (var fs = File.OpenRead(apkPath))
                using (var zip = new ZipArchive(fs, ZipArchiveMode.Read))
                {
                    var entry = zip.GetEntry("AndroidManifest.xml");
                    if (entry == null)
                    {
                        return null;
                    }

                    using (var s = entry.Open())
                    using (var ms = new MemoryStream())
                    {
                        s.CopyTo(ms);
                        return ParsePackage(ms.ToArray());
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        private static string ParsePackage(byte[] d)
        {
            if (d.Length < 8 || U16(d, 0) != 0x0003)
            {
                return null;
            }

            int pos = U16(d, 2);
            List<string> strings = null;

            while (pos + 8 <= d.Length)
            {
                int type = U16(d, pos);
                int headerSize = U16(d, pos + 2);
                int size = I32(d, pos + 4);
                if (size < 8 || pos + size > d.Length)
                {
                    break;
                }

                if (type == 0x0001)
                {
                    strings = ReadStrings(d, pos);
                }
                else if (type == 0x0102 && strings != null)
                {
                    string pkg = ReadElementPackage(d, pos, headerSize, strings);
                    if (!string.IsNullOrEmpty(pkg))
                    {
                        return pkg;
                    }
                }

                pos += size;
            }

            return null;
        }

        private static string ReadElementPackage(byte[] d, int pos, int headerSize, List<string> strings)
        {
            int nameIdx = I32(d, pos + 20);
            if (nameIdx < 0 || nameIdx >= strings.Count || strings[nameIdx] != "manifest")
            {
                return null;
            }

            int attrStart = pos + headerSize + U16(d, pos + 24);
            int attrSize = U16(d, pos + 26);
            int attrCount = U16(d, pos + 28);

            for (int i = 0; i < attrCount; i++)
            {
                int a = attrStart + i * attrSize;
                if (a + 20 > d.Length)
                {
                    break;
                }

                int attrNameIdx = I32(d, a + 4);
                if (attrNameIdx < 0 || attrNameIdx >= strings.Count || strings[attrNameIdx] != "package")
                {
                    continue;
                }

                int rawIdx = I32(d, a + 8);
                if (rawIdx >= 0 && rawIdx < strings.Count)
                {
                    return strings[rawIdx];
                }

                int dataType = d[a + 15];
                int dataVal = I32(d, a + 16);
                if (dataType == 0x03 && dataVal >= 0 && dataVal < strings.Count)
                {
                    return strings[dataVal];
                }
            }

            return null;
        }

        private static List<string> ReadStrings(byte[] d, int start)
        {
            int headerSize = U16(d, start + 2);
            int count = I32(d, start + 8);
            int flags = I32(d, start + 16);
            int stringsStart = I32(d, start + 20);
            bool utf8 = (flags & 0x100) != 0;

            var list = new List<string>(count);
            int offsets = start + headerSize;
            int dataBase = start + stringsStart;

            for (int i = 0; i < count; i++)
            {
                int p = dataBase + I32(d, offsets + i * 4);
                if (p < 0 || p >= d.Length)
                {
                    list.Add(string.Empty);
                    continue;
                }

                if (utf8)
                {
                    p = SkipLen8(d, p);
                    int byteLen;
                    p = ReadLen8(d, p, out byteLen);
                    list.Add(byteLen > 0 && p + byteLen <= d.Length
                        ? Encoding.UTF8.GetString(d, p, byteLen)
                        : string.Empty);
                }
                else
                {
                    int len = U16(d, p);
                    p += 2;
                    if ((len & 0x8000) != 0)
                    {
                        len = ((len & 0x7FFF) << 16) | U16(d, p);
                        p += 2;
                    }

                    list.Add(len > 0 && p + len * 2 <= d.Length
                        ? Encoding.Unicode.GetString(d, p, len * 2)
                        : string.Empty);
                }
            }

            return list;
        }

        private static int SkipLen8(byte[] d, int p)
        {
            int len;
            return ReadLen8(d, p, out len);
        }

        private static int ReadLen8(byte[] d, int p, out int len)
        {
            len = d[p++];
            if ((len & 0x80) != 0)
            {
                len = ((len & 0x7F) << 8) | d[p++];
            }

            return p;
        }

        private static int U16(byte[] d, int p)
        {
            return d[p] | (d[p + 1] << 8);
        }

        private static int I32(byte[] d, int p)
        {
            return d[p] | (d[p + 1] << 8) | (d[p + 2] << 16) | (d[p + 3] << 24);
        }
    }
}