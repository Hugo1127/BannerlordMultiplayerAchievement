using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Xml;

namespace WarmupBotsTweaks
{
    /// <summary>
    /// 读取模块目录下的 warmup_bots_config.xml：懒加载、非法值回退默认值，
    /// 日志写控制台与 warmup_bots.log，连续异常过多自动停用。
    /// </summary>
    public static class WarmupBotsConfig
    {
        // ── 默认值 ──
        public const bool DefaultEnabled = true;
        public const bool DefaultOnlyCaptainMode = true;
        public const bool DefaultLogSpawn = false;

        // ── AI 阵营补兵 ──
        public const bool DefaultGiveAiTeamsTroops = true;

        // ── 刷兵位置分散 ──
        public const bool DefaultSpreadSpawnPositions = true;
        public const float DefaultSpawnSpreadRadius = 6f;
        public const float DefaultSpawnSpreadSpacing = 1.1f;

        private const int MaxErrorsBeforeDisable = 10;
        private const long MaxLogBytes = 2L * 1024L * 1024L;

        public static bool Enabled { get; private set; } = DefaultEnabled;

        /// <summary>只在 Captain（领军）模式生效。</summary>
        public static bool OnlyCaptainMode { get; private set; } = DefaultOnlyCaptainMode;

        /// <summary>是否打印每次分配阵型/指派队长的详细日志。</summary>
        public static bool LogSpawn { get; private set; } = DefaultLogSpawn;

        /// <summary>
        /// AI 阵营补兵：只有 AI 的阵营（NumberOfBotsTeam1/2 &gt; 0 且没有真人）
        /// 在热身期也补一个阵型编队。
        /// </summary>
        public static bool GiveAiTeamsTroops { get; private set; } = DefaultGiveAiTeamsTroops;

        /// <summary>
        /// 热身期把刷兵点周围的落点分散开（同心环），避免一帧内上百个 Agent 落在同一坐标。
        /// 这是“复活被挤住 / 偶发崩溃”的主要修复项，建议保持 true。
        /// </summary>
        public static bool SpreadSpawnPositions { get; private set; } = DefaultSpreadSpawnPositions;

        /// <summary>分散半径（米）。原版刷兵点为圆心，Agent 落点最远不超过这个距离。</summary>
        public static float SpawnSpreadRadius { get; private set; } = DefaultSpawnSpreadRadius;

        /// <summary>相邻落点间距（米）。越小越密（更省地方，但更挤）。</summary>
        public static float SpawnSpreadSpacing { get; private set; } = DefaultSpawnSpreadSpacing;

        public static string ConfigPath { get; private set; } = "<未解析>";

        /// <summary>实际写入的日志文件绝对路径（排障时直接去这里找）。</summary>
        public static string LogFilePath { get; private set; }

        /// <summary>连续异常过多时自动停用（防把服务器 tick 拖垮）。</summary>
        public static bool AutoDisabled { get; private set; }

        private static bool _loaded;
        private static int _errorCount;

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

            ConfigPath = Path.Combine(dir, "warmup_bots_config.xml");
            LoadFrom(ConfigPath);
        }

        /// <summary>从指定路径解析配置，供启动时加载与自检使用。</summary>
        public static void LoadFrom(string path)
        {
            _loaded = true;
            ConfigPath = path;
            EnsureLogPath();

            bool enabled = DefaultEnabled;
            bool onlyCaptain = DefaultOnlyCaptainMode;
            bool logSpawn = DefaultLogSpawn;
            bool giveAiTeamsTroops = DefaultGiveAiTeamsTroops;
            bool spreadSpawnPositions = DefaultSpreadSpawnPositions;
            float spawnSpreadRadius = DefaultSpawnSpreadRadius;
            float spawnSpreadSpacing = DefaultSpawnSpreadSpacing;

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

                    XmlNode root = doc.SelectSingleNode("/WarmupBotsTweaksConfig");
                    if (root != null)
                    {
                        enabled = ReadBool(root, "Enabled", enabled);
                        onlyCaptain = ReadBool(root, "OnlyCaptainMode", onlyCaptain);
                        logSpawn = ReadBool(root, "LogSpawn", logSpawn);
                        giveAiTeamsTroops = ReadBool(root, "GiveAiTeamsTroops", giveAiTeamsTroops);

                        spreadSpawnPositions = ReadBool(root, "SpreadSpawnPositions", spreadSpawnPositions);
                        spawnSpreadRadius = ReadFloat(root, "SpawnSpreadRadius", spawnSpreadRadius);
                        spawnSpreadSpacing = ReadFloat(root, "SpawnSpreadSpacing", spawnSpreadSpacing);
                    }
                    else
                    {
                        Log("配置根节点 <WarmupBotsTweaksConfig> 不存在，使用默认配置");
                    }
                }
            }
            catch (Exception e)
            {
                enabled = DefaultEnabled;
                onlyCaptain = DefaultOnlyCaptainMode;
                logSpawn = DefaultLogSpawn;
                giveAiTeamsTroops = DefaultGiveAiTeamsTroops;
                spreadSpawnPositions = DefaultSpreadSpawnPositions;
                spawnSpreadRadius = DefaultSpawnSpreadRadius;
                spawnSpreadSpacing = DefaultSpawnSpreadSpacing;
                Log("配置读取出错，使用默认配置：" + e.Message);
            }

            Enabled = enabled;
            OnlyCaptainMode = onlyCaptain;
            LogSpawn = logSpawn;
            GiveAiTeamsTroops = giveAiTeamsTroops;
            SpreadSpawnPositions = spreadSpawnPositions;
            SpawnSpreadRadius = spawnSpreadRadius;
            SpawnSpreadSpacing = spawnSpreadSpacing;

            LogCurrent();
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
                Log("连续异常达到 " + MaxErrorsBeforeDisable + " 次，已自动停用热身补兵（服务器继续正常运行）");
            }
        }

        public static void Log(string message)
        {
            string line = "[WarmupBotsTweaks] " + message;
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

        /// <summary>只在 LogSpawn 打开时打印的详细日志。</summary>
        public static void LogVerbose(string message)
        {
            if (LogSpawn)
            {
                Log(message);
            }
        }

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
                    LogFilePath = Path.Combine(dirs[0], "warmup_bots.log");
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
                    string path = Path.Combine(dir, "warmup_bots.log");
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
                "配置: 启用={0} 仅领军模式={1} 详细日志={2} AI阵营补兵={3} | 刷兵位置分散={4}(半径{5}/间距{6}) | 配置={7} 日志={8}",
                Enabled,
                OnlyCaptainMode,
                LogSpawn,
                GiveAiTeamsTroops,
                SpreadSpawnPositions,
                SpawnSpreadRadius,
                SpawnSpreadSpacing,
                ConfigPath,
                LogFilePath ?? "<尚未写入>"));
        }

        private static float ReadFloat(XmlNode root, string key, float fallback)
        {
            XmlNode node = root.SelectSingleNode(key);
            if (node == null || node.InnerText == null)
            {
                return fallback;
            }

            string value = node.InnerText.Trim();
            float parsed;
            if (float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed))
            {
                if (float.IsNaN(parsed) || float.IsInfinity(parsed))
                {
                    Log("配置项 " + key + "=\"" + value + "\" 不是有效数字，使用默认值 " + fallback);
                    return fallback;
                }

                return parsed;
            }

            Log("配置项 " + key + "=\"" + value + "\" 不是有效数字，使用默认值 " + fallback);
            return fallback;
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

            Log("配置项 " + key + "=\"" + value + "\" 不是 true/false，使用默认值 " + fallback);
            return fallback;
        }

        private static string ResolveModuleDirectory()
        {
            // 1) 正常情况：模块系统已初始化，用官方 API。
            //    注意：ModuleHelper 可能返回相对路径，必须立刻转成绝对路径。
            try
            {
                string path = TaleWorlds.ModuleManager.ModuleHelper.GetModuleFullPath("WarmupBotsTweaks");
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

            // 2) 后备：DLL 位于 Modules/WarmupBotsTweaks/bin/Win64_Shipping_Server/，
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
