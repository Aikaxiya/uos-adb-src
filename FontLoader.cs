using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace UosAdb
{
    /// <summary>
    /// 内置字体加载器。
    ///
    /// 字体文件随程序集一起打包（csproj 里 Build Action = Resource），
    /// 用户无需在系统里安装字体，程序启动时从程序集内部读取并生成 FontFamily。
    ///
    /// 为什么用 Resource 而不是 EmbeddedResource：
    /// WPF 的字体系统只认程序集内的 pack 资源（.g.resources），
    /// 而 .NET Framework 版 System.Windows.Media.Fonts 并没有
    /// GetFontFamilies(Stream) 这个重载（只有 string / Uri），
    /// 因此裸 EmbeddedResource 流无法直接变成 FontFamily。
    /// Resource 同样是把 ttf 二进制嵌进 exe，只是能被 WPF 寻址。
    /// </summary>
    internal static class FontLoader
    {
        /// <summary>字体文件名（放在 Fonts 目录下，随项目编译进程序集）。</summary>
        public const string EmbeddedFileName = "HarmonyOS_Sans.ttf";

        /// <summary>用「设」字判断字体是否包含中文字形。</summary>
        private const int CjkProbe = 0x8BBE;

        /// <summary>最终生效的界面字体。</summary>
        public static FontFamily AppFont { get; private set; }

        /// <summary>字体来源描述，用于「关于」页展示与排错。</summary>
        public static string Source { get; private set; }

        public static bool IsEmbedded { get; private set; }

        public static void Initialize()
        {
            FontFamily embedded = TryPackFolder();
            bool usable = embedded != null && HasCjk(embedded);

            AppFont = usable ? embedded : Fallback();

            if (embedded != null && !usable)
                Source = "系统字体：Microsoft YaHei UI（内置 " + EmbeddedFileName + " 不含中文字形，已回退）";

            if (Application.Current != null)
            {
                // 覆盖 App.xaml 里的占位字体；窗口用 DynamicResource 引用，会自动生效
                Application.Current.Resources["AppFont"] = AppFont;
            }
        }

        // ---------------------------------------------------------------
        // 枚举程序集内 Fonts 目录下的字体，优先取 HarmonyOS 家族
        // ---------------------------------------------------------------
        private static FontFamily TryPackFolder()
        {
            try
            {
                ICollection<FontFamily> families = Fonts.GetFontFamilies(new Uri("pack://application:,,,/Fonts/"));

                FontFamily first = null;
                foreach (FontFamily f in families)
                {
                    if (first == null) first = f;

                    string name = null;
                    try { name = f.Source; }
                    catch { }

                    if (!string.IsNullOrEmpty(name)
                        && name.IndexOf("HarmonyOS", StringComparison.OrdinalIgnoreCase) >= 0)
                        return Accept(f);
                }

                if (first != null) return Accept(first);
            }
            catch
            {
                // 没有字体资源时这里会抛异常，直接走回退
            }
            return null;
        }

        private static FontFamily Accept(FontFamily family)
        {
            IsEmbedded = true;

            string name = null;
            try { name = family.Source; }
            catch { }

            Source = "内置字体：" + (string.IsNullOrEmpty(name) ? EmbeddedFileName : name);
            return family;
        }

        /// <summary>
        /// 字体是否真的包含中文字形。
        /// HarmonyOS Sans（无 SC 后缀）是仅含西文的版本，只有 800 多个字形，
        /// 直接用它会让中文回退到宋体，出现中英混排、字号忽大忽小的「发虚」观感。
        /// </summary>
        private static bool HasCjk(FontFamily family)
        {
            try
            {
                foreach (Typeface typeface in family.GetTypefaces())
                {
                    GlyphTypeface glyph;
                    if (typeface.TryGetGlyphTypeface(out glyph)
                        && glyph.CharacterToGlyphMap.ContainsKey(CjkProbe))
                        return true;
                }
            }
            catch
            {
            }
            return false;
        }

        // ---------------------------------------------------------------
        // 兜底：系统字体
        // ---------------------------------------------------------------
        private static FontFamily Fallback()
        {
            IsEmbedded = false;
            Source = "系统字体：Microsoft YaHei UI（Fonts 目录未找到可用中文字体）";
            return new FontFamily("Microsoft YaHei UI, Segoe UI, SimSun");
        }
    }
}
