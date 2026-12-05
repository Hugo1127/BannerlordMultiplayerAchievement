using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Xml;

namespace LifestealTweaks
{
    /// <summary>
    /// 读取模块目录下的 lifesteal_config.xml：懒加载，非法值回退默认值，
    /// 日志同时写控制台与 lifesteal.log，连续异常过多自动停用。
    /// </summary>
    public static class LifestealConfig
    {
        // ── 默认值 ──
        public const float DefaultHealMultiplier = 0.5f;
        public const float DefaultMaxHealPerHit = 0f;
        public const bool DefaultCountFriendlyFire = false;

        // ── 硬性安全区间（超出即夹回并告警）──
        public const float MinHealMultiplier = 0f;
        public const float MaxHealMultiplier = 100f;
        public const float MinMaxHealPerHit = 0f;
        public const float MaxMaxHealPerHit = 1000000f;

        // ── 建议上限（超过只告警）──
        public const float WarnHealMultiplierAbove = 5f;
        public const float WarnHealMultiplierExtreme = 20f;

        private const int MaxErrorsBeforeDisable = 10;
        private const long MaxLogBytes = 2L * 1024L * 1024L;

        public static bool Enabled { get; private set; } = true;

        /// <summary>回复倍率：1.0 = 回复与伤害等量的血量。</summary>
        public static float HealMultiplier { get; private set; } = DefaultHealMultiplier;

        /// <summary>单次回血上限；0 表示不限制。</summary>
        public static float MaxHealPerHit { get; private set; } = DefaultMaxHealPerHit;

        /// <summary>是否把友军伤害也算作吸血来源。</summary>
        public static bool CountFriendlyFire { get; private set; } = DefaultCountFriendlyFire;

        public static bool LogHeal { get; private set; }

        public static string ConfigPath { get; private set; } = "<未解析>";

        /// <summary>实际写入的日志文件绝对路径（排障时直接去这里找）。</summary>
        public static string LogFilePath { get; private set; }

        /// <summary>连续异常过多时自动停用（防把服务器 tick 拖垮）。</summary>
        public static bool AutoDisabled { get; private set; }

        private static bool _loaded;
        private static int _errorCount;

        /// <summary>首次调用时读取配置，之后直接复用。</summary>
        public static void EnsureLoaded()
        {
            if (_loaded)
            {
                return;
            }

            _loaded = true;
            Load();
        }

        public static void Load()
        {
            string dir = ResolveModuleDirectory();
            if (dir == null)
            {
                Log("找不到模块目录，使用默认配置");
                LogCurrent();
                return;
            }

            ConfigPath = Path.Combine(dir, "lifesteal_config.xml");
            LoadFrom(ConfigPath);
        }

        /// <summary>从指定路径解析配置，供启动时加载与自检使用。</summary>
        public static void LoadFrom(string path)
        {
            _loaded = true;
            ConfigPath = path;
            EnsureLogPath();

            bool enabled = true;
            float multiplier = DefaultHealMultiplier;
            float maxPerHit = DefaultMaxHealPerHit;
            bool friendlyFire = DefaultCountFriendlyFire;
            bool logHeal = false;

            try
            {
                if (!File.Exists(path))
                {
                    Log("配置不存在: " + path + "，使用默认配置");
                }
                else
                {
                    var doc = new XmlDocument();
                    doc.Load(path);

                    XmlNode root = doc.SelectSingleNode("/LifestealTweaksConfig");
                    if (root != null)
                    {
                        enabled = ReadBool(root, "Enabled", enabled);

                        float parsed;
                        if (TryFloat(root.SelectSingleNode("HealMultiplier"), out parsed))
                        {
                            multiplier = ClampAndWarn("HealMultiplier", parsed, MinHealMultiplier, MaxHealMultiplier);
                        }

                        if (TryFloat(root.SelectSingleNode("MaxHealPerHit"), out parsed))
                        {
                            maxPerHit = ClampAndWarn("MaxHealPerHit", parsed, MinMaxHealPerHit, MaxMaxHealPerHit);
                        }

                        friendlyFire = ReadBool(root, "CountFriendlyFire", friendlyFire);
                        logHeal = ReadBool(root, "LogHeal", logHeal);
                    }
                }
            }
            catch (Exception e)
            {
                enabled = true;
                multiplier = DefaultHealMultiplier;
                maxPerHit = DefaultMaxHealPerHit;
                friendlyFire = DefaultCountFriendlyFire;
                logHeal = false;
                Log("配置读取出错，使用默认配置：" + e.Message);
            }

            Enabled = enabled;
            HealMultiplier = multiplier;
            MaxHealPerHit = maxPerHit;
            CountFriendlyFire = friendlyFire;
            LogHeal = logHeal;

            LogCurrent();
            WarnIfExtreme();
        }

        /// <summary>钩子里是否应该继续执行（总开关 + 熔断）。</summary>
        public static bool IsEnabled()
        {
            return Enabled && !AutoDisabled;
        }

        /// <summary>钩子内部异常统一上报：限频打印，连续失败自动停用。</summary>
        public static void ReportError(string where, Exception e)
        {
            _errorCount++;

            if (_errorCount <= 3 || _errorCount % 50 == 0)
            {
                Log(where + " 异常：" + e.Message);
            }

            if (!AutoDisabled && _errorCount >= MaxErrorsBeforeDisable)
            {
                AutoDisabled = true;
                Log("连续异常达到 " + MaxErrorsBeforeDisable + " 次，已自动停用吸血（服务器继续正常运行）");
            }
        }

        public static void Log(string message)
        {
            string line = "[LifestealTweaks] " + message;
            Console.WriteLine(line);

            try
            {
                AppendToFile(line);
            }
            catch
            {
                // 日志失败绝不能影响游戏
            }
        }

        /// <summary>首行日志也要能报出日志路径，所以先把候选目录算好。</summary>
        private static void EnsureLogPath()
        {
            if (!string.IsNullOrEmpty(LogFilePath))
            {
                return;
            }

            try
            {
                List<string> dirs = LogDirectoryCandidates();
                if (dirs.Count > 0)
                {
                    LogFilePath = Path.Combine(dirs[0], "lifesteal.log");
                }
            }
            catch
            {
                // 忽略：真写不进去时 AppendToFile 会依次尝试其它候选目录
            }
        }

        private static void AppendToFile(string line)
        {
            string text = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + " " + line + Environment.NewLine;

            foreach (string dir in LogDirectoryCandidates())
            {
                try
                {
                    string path = Path.Combine(dir, "lifesteal.log");
                    var info = new FileInfo(path);
                    if (info.Exists && info.Length > MaxLogBytes)
                    {
                        File.WriteAllText(path, string.Empty); // 超过 2MB 直接重开，避免无限增长
                    }

                    File.AppendAllText(path, text, Encoding.UTF8);
                    LogFilePath = path;
                    return;
                }
                catch
                {
                    // 换下一个候选目录
                }
            }
        }

        /// <summary>日志目录候选：模块目录 → DLL 目录 → 进程当前目录（全部转绝对路径）。</summary>
        private static List<string> LogDirectoryCandidates()
        {
            var result = new List<string>(3);

            string moduleDir = ResolveModuleDirectory();
            if (!string.IsNullOrEmpty(moduleDir))
            {
                result.Add(moduleDir);
            }

            string assemblyDir = null;
            try
            {
                assemblyDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            }
            catch
            {
                // 忽略
            }

            if (!string.IsNullOrEmpty(assemblyDir) && assemblyDir != moduleDir)
            {
                result.Add(assemblyDir);
            }

            try
            {
                string cwd = Directory.GetCurrentDirectory();
                if (!string.IsNullOrEmpty(cwd) && !result.Contains(cwd))
                {
                    result.Add(cwd);
                }
            }
            catch
            {
                // 忽略
            }

            return result;
        }

        private static void LogCurrent()
        {
            Log(string.Format(
                CultureInfo.InvariantCulture,
                "配置: 启用={0} 倍率={1} 单次上限={2} 友伤={3} 日志={4} | 配置={5} 日志={6}",
                Enabled,
                HealMultiplier,
                MaxHealPerHit,
                CountFriendlyFire,
                LogHeal,
                ConfigPath,
                LogFilePath ?? "<尚未写入>"));
        }

        /// <summary>极端倍率只告警，不擅自改用户的值。</summary>
        private static void WarnIfExtreme()
        {
            if (!Enabled)
            {
                return;
            }

            try
            {
                if (HealMultiplier <= 0f)
                {
                    Log("提示: HealMultiplier = 0，吸血不会生效。");
                }
                else if (HealMultiplier > WarnHealMultiplierExtreme)
                {
                    Log(string.Format(
                        CultureInfo.InvariantCulture,
                        "警告: HealMultiplier={0} 远高于建议值 {1}，玩家会近乎不死；建议先小规模验证。",
                        HealMultiplier,
                        WarnHealMultiplierAbove));
                }
                else if (HealMultiplier > WarnHealMultiplierAbove)
                {
                    Log(string.Format(
                        CultureInfo.InvariantCulture,
                        "警告: HealMultiplier={0} 高于建议值 {1}，吸血会非常强。",
                        HealMultiplier,
                        WarnHealMultiplierAbove));
                }
            }
            catch
            {
                // 告警失败不影响启动
            }
        }

        private static bool ReadBool(XmlNode root, string key, bool fallback)
        {
            XmlNode node = root.SelectSingleNode(key);
            if (node == null || node.InnerText == null)
            {
                return fallback;
            }

            string value = node.InnerText.Trim();
            if (string.Equals(value, "true", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (string.Equals(value, "false", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return fallback;
        }

        private static bool TryFloat(XmlNode node, out float value)
        {
            value = 0f;
            if (node == null || node.InnerText == null)
            {
                return false;
            }

            float parsed;
            if (!float.TryParse(node.InnerText.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out parsed))
            {
                return false;
            }

            if (float.IsNaN(parsed) || float.IsInfinity(parsed))
            {
                return false;
            }

            if (parsed < -1000000f || parsed > 1000000f)
            {
                return false;
            }

            value = parsed;
            return true;
        }

        /// <summary>夹到安全区间；被夹时打印一次告警（含键名），避免用户以为值生效了。</summary>
        private static float ClampAndWarn(string key, float value, float min, float max)
        {
            if (value < min)
            {
                Log(string.Format(CultureInfo.InvariantCulture, "配置项 {0}={1} 低于安全下限 {2}，已按 {2} 生效", key, value, min));
                return min;
            }

            if (value > max)
            {
                Log(string.Format(CultureInfo.InvariantCulture, "配置项 {0}={1} 高于安全上限 {2}，已按 {2} 生效", key, value, max));
                return max;
            }

            return value;
        }

        private static string ResolveModuleDirectory()
        {
            // 1) 正常情况：模块系统已初始化，用官方 API。
            //    注意：ModuleHelper 可能返回相对路径，必须立刻转成绝对路径。
            try
            {
                string path = TaleWorlds.ModuleManager.ModuleHelper.GetModuleFullPath("LifestealTweaks");
                if (!string.IsNullOrEmpty(path))
                {
                    string full = Path.GetFullPath(path);
                    if (Directory.Exists(full))
                    {
                        return full;
                    }
                }
            }
            catch
            {
                // 忽略，走后备方案
            }

            // 2) 后备：DLL 位于 Modules/LifestealTweaks/bin/Win64_Shipping_Server/，
            //    往上两层即模块目录。
            try
            {
                string assemblyDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
                if (!string.IsNullOrEmpty(assemblyDir))
                {
                    string candidate = Path.GetFullPath(Path.Combine(assemblyDir, "..", ".."));
                    if (Directory.Exists(candidate))
                    {
                        return candidate;
                    }
                }
            }
            catch
            {
                // 忽略
            }

            return null;
        }
    }
}
