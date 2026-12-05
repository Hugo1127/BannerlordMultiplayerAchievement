using System;
using System.Collections.Generic;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.Missions.Multiplayer;
using TaleWorlds.ObjectSystem;

namespace WarmupBotsTweaks
{
    /// <summary>
    /// 热身补兵行为：临时置空 WarmupComponent 让原版 OnTick 照常算 troopCount，
    /// 给真人分配空阵型、给纯 AI 阵营补一次编队，并把刷兵落点沿同心环分散。
    /// 坑：模式判定必须用 gameMode.GetMissionType()，服务器上 MissionLobbyComponent.MissionType
    /// 永远是默认值，用它比较会每帧提前返回。
    /// </summary>
    public sealed class WarmupBotsBehavior : MissionBehavior
    {
        private sealed class Reservation
        {
            public readonly MissionPeer Peer;
            public readonly Team Team;
            public readonly Formation Formation;

            public Reservation(MissionPeer peer, Team team, Formation formation)
            {
                Peer = peer;
                Team = team;
                Formation = formation;
            }
        }

        private MissionMultiplayerGameModeBase _gameMode;
        private MultiplayerWarmupComponent _warmup;
        private MissionLobbyComponent _lobby;
        private SpawnComponent _spawnComponent;

        private MultiplayerWarmupComponent _savedWarmupComponent;
        private bool _warmupComponentNulled;

        private bool _cachedLogged;
        private bool _modeMismatchLogged;
        private bool _modeConfirmLogged;
        private bool _optionWarningLogged;
        private float _nextStatusLogTime;

        private readonly List<Reservation> _reserved = new List<Reservation>();
        private readonly HashSet<MissionPeer> _sergeantSynced = new HashSet<MissionPeer>();

        // ── AI 阵营补兵：每个符合条件（无真人且允许刷 bot）的阵营只补一次 ──
        private readonly HashSet<BattleSideEnum> _aiTeamsFilled = new HashSet<BattleSideEnum>();
        private readonly List<Formation> _aiFormations = new List<Formation>();
        private bool _aiTeamsFailed;

        // ── 刷兵点分散（FFA / FlagDomination 两种原版行为各一个子类） ──
        private SpawnFrameBehaviorBase _spreadBehavior;
        private SpawnFrameBehaviorBase _savedSpawnFrameBehavior;
        private bool _spreadWasFfa;
        private bool _spreadDisabled;
        private int _spreadInstallCount;

        public override MissionBehaviorType BehaviorType
        {
            get { return MissionBehaviorType.Other; }
        }

        /// <summary>本行为是运行时 AddMissionBehavior 加入的，已错过 OnBehaviorInitialize 批次，依赖在这里缓存。</summary>
        public override void OnCreated()
        {
            base.OnCreated();
            TryCacheBehaviors();
        }

        public override void OnBehaviorInitialize()
        {
            // 兜底：若把本行为提前加入，也会走这里。
            TryCacheBehaviors();
        }

        private void TryCacheBehaviors()
        {
            try
            {
                Mission mission = Mission;
                if (mission == null)
                {
                    return;
                }

                if (_gameMode == null)
                {
                    _gameMode = mission.GetMissionBehavior<MissionMultiplayerGameModeBase>();
                }

                if (_warmup == null)
                {
                    _warmup = mission.GetMissionBehavior<MultiplayerWarmupComponent>();
                }

                if (_lobby == null)
                {
                    _lobby = mission.GetMissionBehavior<MissionLobbyComponent>();
                }

                if (_spawnComponent == null && _gameMode != null)
                {
                    _spawnComponent = _gameMode.SpawnComponent;
                }

                if (_spawnComponent == null)
                {
                    _spawnComponent = mission.GetMissionBehavior<SpawnComponent>();
                }

                WarmupBotsRuntime.ValidateApi();

                if (!_cachedLogged && _gameMode != null)
                {
                    _cachedLogged = true;
                    WarmupBotsConfig.Log("WarmupBotsBehavior 已初始化 | gameMode=" + (_gameMode != null)
                        + " warmup=" + (_warmup != null)
                        + " lobby=" + (_lobby != null)
                        + " spawnComponent=" + (_spawnComponent != null));
                }
            }
            catch (Exception e)
            {
                WarmupBotsConfig.ReportError("TryCacheBehaviors", e);
            }
        }

        public override void OnMissionTick(float dt)
        {
            try
            {
                Tick();
            }
            catch (Exception e)
            {
                WarmupBotsConfig.ReportError("OnMissionTick", e);
            }
        }

        public override void OnRemoveBehavior()
        {
            try
            {
                RestoreWarmupComponent();
                RestoreSpreadBehavior();
                ClearReservations();
                ClearAiFormations();
            }
            catch (Exception e)
            {
                WarmupBotsConfig.ReportError("OnRemoveBehavior", e);
            }

            base.OnRemoveBehavior();
        }

        protected override void OnEndMission()
        {
            try
            {
                RestoreWarmupComponent();
                RestoreSpreadBehavior();
                ClearAiFormations();
            }
            catch (Exception e)
            {
                WarmupBotsConfig.ReportError("OnEndMission", e);
            }

            base.OnEndMission();
        }

        private void Tick()
        {
            if (!WarmupBotsConfig.IsEnabled() || !WarmupBotsRuntime.ApiValid)
            {
                StandDown();
                return;
            }

            if (_gameMode == null || _warmup == null || _spawnComponent == null)
            {
                TryCacheBehaviors();
            }

            if (_gameMode == null || _warmup == null)
            {
                StandDown();
                return;
            }

            MultiplayerGameType gameType = ResolveGameType();

            if (WarmupBotsConfig.OnlyCaptainMode && gameType != MultiplayerGameType.Captain)
            {
                if (!_modeMismatchLogged)
                {
                    _modeMismatchLogged = true;
                    WarmupBotsConfig.Log("当前模式 " + gameType + "(" + (int)gameType
                        + ") 不是领军模式，热身补兵不生效（OnlyCaptainMode=true）");
                }

                StandDown();
                return;
            }

            if (!_modeConfirmLogged)
            {
                _modeConfirmLogged = true;
                WarmupBotsConfig.Log("已确认领军模式（GetMissionType=" + gameType + "），开始接管热身刷兵");
                LogAchievementGateDiagnostics();
            }

            // get_IsInWarmup() = WarmupState != Ended；false 即 Ended（正式回合已开始）。
            if (!_warmup.IsInWarmup)
            {
                StandDown();
                ClearReservations();
                ClearAiFormations();
                return;
            }

            int botsPerFormation = GetBotsPerFormation();
            if (botsPerFormation <= 0 && !_optionWarningLogged)
            {
                _optionWarningLogged = true;
                WarmupBotsConfig.Log("警告: NumberOfBotsPerFormation=" + botsPerFormation
                    + "，即使放开热身门也只会刷出玩家本人（请在服务器配置里设置该值，范围 0-100）");
            }

            // 关键：无论人数是否为 0 都要放开热身门，否则连排查日志都没有。
            NullWarmupComponent();

            // 先换好“刷兵点分散”，再分配阵型 / 刷兵，保证同一帧里的落点已经铺开。
            EnsureSpreadBehavior();

            // 阵型先抢好；真正的兵由原版 SpawningBehaviorBase.OnTick 在本行为之后刷出来
            // （热身门已被置空，所以 troopCount 会照常计算）。
            AssignFormations();

            // 给“没有真人、且原版允许刷 bot”的阵营补一个阵型编队。
            if (botsPerFormation > 0 && WarmupBotsConfig.GiveAiTeamsTroops)
            {
                FillAiTeams(botsPerFormation);
            }

            SyncSergeants();
            LogStatusPeriodically(gameType, botsPerFormation);
        }

        /// <summary>退出热身接管：恢复 WarmupComponent 与原版刷兵点行为。</summary>
        private void StandDown()
        {
            RestoreWarmupComponent();
            RestoreSpreadBehavior();
        }

        /// <summary>
        /// 成就自检（只读）：按客户端的推导规则预测 MissionType —— SingleSpawn 且
        /// NumberOfBotsPerFormation &gt; 0 才是 Captain，否则 KillCountCaptain 不会累加，非 Captain 时告警。
        /// </summary>
        private void LogAchievementGateDiagnostics()
        {
            try
            {
                bool singleSpawn = MultiplayerOptionsExtensions.GetBoolValue(
                    MultiplayerOptions.OptionType.SingleSpawn,
                    MultiplayerOptions.MultiplayerOptionsAccessMode.CurrentMapOptions);

                int botsPerFormation = GetBotsPerFormation();

                MultiplayerGameType predicted = !singleSpawn
                    ? MultiplayerGameType.Skirmish
                    : (botsPerFormation > 0 ? MultiplayerGameType.Captain : MultiplayerGameType.Battle);

                if (predicted == MultiplayerGameType.Captain)
                {
                    WarmupBotsConfig.Log("成就自检: SingleSpawn=" + singleSpawn
                        + " NumberOfBotsPerFormation=" + botsPerFormation
                        + " → 客户端 MissionType 预计=Captain，"
                        + "玩家的兵击杀也会累加 KillCountCaptain（Butcher of Calradia）");
                }
                else
                {
                    WarmupBotsConfig.Log("警告: SingleSpawn=" + singleSpawn
                        + " NumberOfBotsPerFormation=" + botsPerFormation
                        + " → 客户端 MissionType 预计=" + predicted + "(" + (int)predicted + ")，不是 Captain，"
                        + "KillCountCaptain / Butcher of Calradia 不会累加（正式回合也一样）。"
                        + " 请把服务器配置改成 SingleSpawn true 且 NumberOfBotsPerFormation > 0");
                }
            }
            catch (Exception e)
            {
                WarmupBotsConfig.ReportError("LogAchievementGateDiagnostics", e);
            }
        }

        /// <summary>模式判定必须用 gameMode.GetMissionType()，不能用 MissionLobbyComponent.MissionType（服务器上不可信）。</summary>
        private MultiplayerGameType ResolveGameType()
        {
            try
            {
                if (_gameMode != null)
                {
                    return _gameMode.GetMissionType();
                }
            }
            catch (Exception e)
            {
                WarmupBotsConfig.ReportError("GetMissionType", e);
            }

            try
            {
                if (_lobby != null)
                {
                    return _lobby.MissionType;
                }
            }
            catch
            {
                // 忽略
            }

            return MultiplayerGameType.TeamDeathmatch;
        }

        private static int GetBotsPerFormation()
        {
            // 与 SpawningBehaviorBase.OnTick 读取的是同一个 access mode（CurrentMapOptions = 1）。
            return GetIntOption(MultiplayerOptions.OptionType.NumberOfBotsPerFormation);
        }

        private static int GetIntOption(MultiplayerOptions.OptionType type)
        {
            try
            {
                return MultiplayerOptionsExtensions.GetIntValue(
                    type,
                    MultiplayerOptions.MultiplayerOptionsAccessMode.CurrentMapOptions);
            }
            catch
            {
                return 0;
            }
        }

        private void NullWarmupComponent()
        {
            if (_warmupComponentNulled)
            {
                return;
            }

            MultiplayerWarmupComponent current = _gameMode.WarmupComponent;
            if (current == null)
            {
                // 已经被别人置空（或本来就没有），没有可保存的值，不接管。
                WarmupBotsConfig.LogVerbose("WarmupComponent 已为 null，跳过置空");
                return;
            }

            _savedWarmupComponent = current;
            _gameMode.WarmupComponent = null;
            _warmupComponentNulled = true;

            WarmupBotsConfig.Log("热身期已临时置空 MissionMultiplayerGameModeBase.WarmupComponent（让 OnTick 计算 troopCount）");
        }

        private void RestoreWarmupComponent()
        {
            if (!_warmupComponentNulled)
            {
                return;
            }

            try
            {
                if (_gameMode != null && _gameMode.WarmupComponent == null && _savedWarmupComponent != null)
                {
                    _gameMode.WarmupComponent = _savedWarmupComponent;
                    WarmupBotsConfig.Log("已恢复 MissionMultiplayerGameModeBase.WarmupComponent");
                }
            }
            catch (Exception e)
            {
                WarmupBotsConfig.ReportError("RestoreWarmupComponent", e);
            }

            _warmupComponentNulled = false;
            _savedWarmupComponent = null;
        }

        private void AssignFormations()
        {
            List<NetworkCommunicator> peers = GameNetwork.NetworkPeers;
            if (peers == null)
            {
                return;
            }

            for (int i = 0; i < peers.Count; i++)
            {
                NetworkCommunicator networkPeer = peers[i];
                if (networkPeer == null || !networkPeer.IsSynchronized)
                {
                    continue;
                }

                MissionPeer peer = networkPeer.GetComponent<MissionPeer>();
                if (peer == null)
                {
                    continue;
                }

                Team team = peer.Team;
                if (team == null || team.Side == BattleSideEnum.None)
                {
                    continue;
                }

                if (peer.ControlledFormation != null)
                {
                    continue;
                }

                Formation formation = FindEmptyFormation(team);
                if (formation == null)
                {
                    WarmupBotsConfig.LogVerbose("热身分配阵型失败: " + WarmupBotsRuntime.PeerName(peer)
                        + " side=" + team.Side + " 该阵营已没有空阵型");
                    continue;
                }

                formation.ContainsAgentVisuals = true;

                VirtualPlayer player = peer.Peer;
                if (string.IsNullOrEmpty(formation.BannerCode) && player != null)
                {
                    formation.BannerCode = player.BannerCode;
                }

                peer.ControlledFormation = formation;
                _reserved.Add(new Reservation(peer, team, formation));

                WarmupBotsConfig.LogVerbose("热身分配阵型: " + WarmupBotsRuntime.PeerName(peer)
                    + " side=" + team.Side
                    + " formation=" + formation.FormationIndex);
            }
        }

        private static Formation FindEmptyFormation(Team team)
        {
            var formations = team.FormationsIncludingEmpty;
            if (formations != null)
            {
                for (int i = 0; i < formations.Count; i++)
                {
                    Formation formation = formations[i];
                    if (IsEmptyFormation(formation))
                    {
                        return formation;
                    }
                }
            }

            // 兜底：确保步兵阵型存在（Team.GetFormation 会按需创建）。
            try
            {
                Formation infantry = team.GetFormation(FormationClass.Infantry);
                if (IsEmptyFormation(infantry))
                {
                    return infantry;
                }
            }
            catch
            {
                // 忽略
            }

            return null;
        }

        /// <summary>
        /// 与原版 FlagDominationSpawningBehavior/&lt;&gt;c::&lt;SpawnAgents&gt;b__12_0 完全一致的判空规则。
        /// </summary>
        private static bool IsEmptyFormation(Formation formation)
        {
            return formation != null
                && formation.PlayerOwner == null
                && !formation.ContainsAgentVisuals
                && formation.CountOfUnits == 0;
        }

        private void SyncSergeants()
        {
            for (int i = _reserved.Count - 1; i >= 0; i--)
            {
                Reservation reservation = _reserved[i];

                if (reservation.Peer == null || reservation.Peer.ControlledFormation != reservation.Formation)
                {
                    _reserved.RemoveAt(i);
                    continue;
                }

                if (reservation.Peer.ControlledAgent == null)
                {
                    continue;
                }

                if (_sergeantSynced.Contains(reservation.Peer))
                {
                    continue;
                }

                try
                {
                    FormationClass formationClass = Team.GetFormationFormationClass(reservation.Formation);
                    if (reservation.Team.GetFormation(formationClass) == null)
                    {
                        continue;
                    }

                    reservation.Team.AssignPlayerAsSergeantOfFormation(reservation.Peer, formationClass);
                    _sergeantSynced.Add(reservation.Peer);

                    WarmupBotsConfig.LogVerbose("已指派阵型队长: " + WarmupBotsRuntime.PeerName(reservation.Peer)
                        + " class=" + formationClass);
                }
                catch (Exception e)
                {
                    WarmupBotsConfig.ReportError("AssignPlayerAsSergeantOfFormation", e);
                }
            }
        }

        // ────────────────────────── AI 阵营补兵 ──────────────────────────

        /// <summary>
        /// 给“没有真人、且原版允许刷 bot”的阵营补一个阵型编队：每个阵营整段热身期只补一次，
        /// 不分批、不控兵种比例、不打光重生。
        /// </summary>
        private void FillAiTeams(int botsPerFormation)
        {
            if (_aiTeamsFailed || Mission == null)
            {
                return;
            }

            foreach (Team team in Mission.Teams)
            {
                if (team == null)
                {
                    continue;
                }

                if (team.Side == BattleSideEnum.None)
                {
                    continue;
                }

                if (_aiTeamsFilled.Contains(team.Side))
                {
                    continue;
                }

                // 服务器配置里这个阵营本来就不刷 bot（NumberOfBotsTeam1/2 = 0），说明用户不想让它有兵。
                if (GetBotsForSide(team.Side) <= 0)
                {
                    continue;
                }

                // 有真人的阵营由原版按玩家编队刷兵，不在这里抢。
                if (TeamHasHumanPeer(team))
                {
                    continue;
                }

                try
                {
                    Formation formation = FindEmptyFormation(team);
                    if (formation == null)
                    {
                        _aiTeamsFilled.Add(team.Side);
                        WarmupBotsConfig.Log("AI 阵营补兵跳过: side=" + team.Side + " 没有空阵型");
                        continue;
                    }

                    // 标记成“已经有 AgentVisuals”，避免原版把玩家分配到这个阵型里。
                    formation.ContainsAgentVisuals = true;
                    _aiFormations.Add(formation);

                    int spawned = SpawnAiTroops(team, formation, botsPerFormation);
                    _aiTeamsFilled.Add(team.Side);

                    WarmupBotsConfig.Log("AI 阵营热身补兵: side=" + team.Side
                        + " 阵型=" + formation.FormationIndex
                        + " 生成=" + spawned
                        + " 该阵型单位数=" + formation.CountOfUnits);
                }
                catch (Exception e)
                {
                    // 补兵失败只影响这一次，记下来别每帧重试刷日志。
                    _aiTeamsFailed = true;
                    WarmupBotsConfig.ReportError("FillAiTeams", e);
                }
            }
        }

        /// <summary>该阵营上是否有已同步的非服务器端 peer（即真人玩家）。</summary>
        private static bool TeamHasHumanPeer(Team team)
        {
            List<NetworkCommunicator> peers = GameNetwork.NetworkPeers;
            if (peers == null)
            {
                return false;
            }

            for (int i = 0; i < peers.Count; i++)
            {
                NetworkCommunicator networkPeer = peers[i];
                if (networkPeer == null || !networkPeer.IsSynchronized || networkPeer.IsServerPeer)
                {
                    continue;
                }

                MissionPeer peer = networkPeer.GetComponent<MissionPeer>();
                if (peer == null || peer.Team != team)
                {
                    continue;
                }

                return true;
            }

            return false;
        }

        /// <summary>一次刷满该阵型编队（刷兵序列照抄原版 SpawnBotInBotFormation），返回实际生成的 Agent 数。</summary>
        private int SpawnAiTroops(Team team, Formation formation, int botsPerFormation)
        {
            BasicCultureObject cultureTeam1 = GetCulture(MultiplayerOptions.OptionType.CultureTeam1);
            BasicCultureObject cultureTeam2 = GetCulture(MultiplayerOptions.OptionType.CultureTeam2);
            BasicCultureObject culture = team.Side == BattleSideEnum.Attacker ? cultureTeam1 : cultureTeam2;

            // 配色要两个文化都在，缺一个就整体跳过（与原版 MultiplayerBattleColors 的前提一致）。
            if (culture == null || cultureTeam1 == null || cultureTeam2 == null)
            {
                WarmupBotsConfig.Log("AI 阵营补兵跳过: 拿不到阵营文化（side=" + team.Side + "）");
                return 0;
            }

            var classes = new List<MultiplayerClassDivisions.MPHeroClass>();
            foreach (MultiplayerClassDivisions.MPHeroClass heroClass in MultiplayerClassDivisions.GetMPHeroClasses(culture))
            {
                if (heroClass != null)
                {
                    classes.Add(heroClass);
                }
            }

            if (classes.Count == 0)
            {
                WarmupBotsConfig.Log("AI 阵营补兵跳过: 文化 " + culture.StringId + " 没有可用兵种");
                return 0;
            }

            // 兵种随机：整批用同一个 MPHeroClass（这就是“随机散兵”，不做比例）。
            MultiplayerClassDivisions.MPHeroClass chosenClass = classes[MBRandom.RandomInt(classes.Count)];
            BasicCharacterObject troop = chosenClass.TroopCharacter;
            if (troop == null)
            {
                return 0;
            }

            int count = MPPerkObject.GetTroopCount(chosenClass, botsPerFormation, null);
            if (count < 1)
            {
                count = 1;
            }

            // 上限保护：原版一个阵型也不会超过这个量级，避免一波刷爆 Agent 上限。
            if (count > 80)
            {
                count = 80;
            }

            MultiplayerBattleColors colors = MultiplayerBattleColors.CreateWith(cultureTeam1, cultureTeam2);
            MultiplayerBattleColors.MultiplayerCultureColorInfo colorInfo =
                ReferenceEquals(culture, cultureTeam1) ? colors.AttackerColors : colors.DefenderColors;

            int spawned = 0;
            for (int i = 0; i < count; i++)
            {
                AgentBuildData buildData = new AgentBuildData(troop)
                    .Team(team)
                    .TroopOrigin(new BasicBattleAgentOrigin(troop))
                    .VisualsIndex(i)
                    .EquipmentSeed(GetRandomFaceSeed(troop, i))
                    .Formation(formation)
                    .IsFemale(troop.IsFemale)
                    .ClothingColor1(colorInfo.ClothingColor1Uint)
                    .ClothingColor2(colorInfo.ClothingColor2Uint);

                Equipment equipment = Equipment.GetRandomEquipmentElements(
                    troop, false, Equipment.EquipmentType.Invalid, buildData.AgentEquipmentSeed);
                buildData.Equipment(equipment);

                buildData.BodyProperties(BodyProperties.GetRandomBodyProperties(
                    buildData.AgentRace,
                    buildData.AgentIsFemale,
                    troop.GetBodyPropertiesMin(false),
                    troop.GetBodyPropertiesMax(false),
                    (int)buildData.AgentOverridenSpawnEquipment.HairCoverType,
                    buildData.AgentEquipmentSeed,
                    troop.BodyPropertyRange.HairTags,
                    troop.BodyPropertyRange.BeardTags,
                    troop.BodyPropertyRange.TattooTags,
                    0f));

                // 每个兵各取一次刷兵点：热身期这时已经是分散行为，所以不会全部重合。
                if (_spawnComponent != null)
                {
                    MatrixFrame frame = _spawnComponent.GetSpawnFrame(team, troop.HasMount(), true);
                    if (!frame.IsIdentity)
                    {
                        buildData.InitialPosition(frame.origin);
                        buildData.InitialDirection(frame.rotation.f.AsVec2.Normalized());
                    }
                }

                Agent agent = Mission.SpawnAgent(buildData, false, null, null);
                if (agent != null)
                {
                    // 原版这里用 (AIStateFlag)3 = Alarmed，让这批兵进入警戒状态而不是站着发呆。
                    agent.SetAlarmState(Agent.AIStateFlag.Alarmed);
                    spawned++;
                }
            }

            return spawned;
        }

        /// <summary>人数沿用服务器配置（与 SpawningBehaviorBase 读同一个 access mode），负数按 0 处理。</summary>
        private static int GetBotsForSide(BattleSideEnum side)
        {
            return GetIntOption(side == BattleSideEnum.Attacker
                ? MultiplayerOptions.OptionType.NumberOfBotsTeam1
                : MultiplayerOptions.OptionType.NumberOfBotsTeam2);
        }

        private static BasicCultureObject GetCulture(MultiplayerOptions.OptionType type)
        {
            try
            {
                string id = MultiplayerOptionsExtensions.GetStrValue(
                    type, MultiplayerOptions.MultiplayerOptionsAccessMode.CurrentMapOptions);

                if (string.IsNullOrEmpty(id) || MBObjectManager.Instance == null)
                {
                    return null;
                }

                return MBObjectManager.Instance.GetObject<BasicCultureObject>(id);
            }
            catch
            {
                return null;
            }
        }

        private int GetRandomFaceSeed(BasicCharacterObject troop, int index)
        {
            try
            {
                if (_lobby != null)
                {
                    return _lobby.GetRandomFaceSeedForCharacter(troop, index);
                }
            }
            catch
            {
                // 兜底：随机种子即可
            }

            return MBRandom.RandomInt();
        }

        /// <summary>
        /// 收尾：把我们标记过“已含 AgentVisuals”的空阵型还原，避免影响正式回合的阵型分配。
        /// 只还原仍然空着（没有玩家、没有单位）的阵型。
        /// </summary>
        private void ClearAiFormations()
        {
            for (int i = 0; i < _aiFormations.Count; i++)
            {
                try
                {
                    Formation formation = _aiFormations[i];
                    if (formation != null && formation.CountOfUnits == 0 && formation.PlayerOwner == null)
                    {
                        formation.ContainsAgentVisuals = false;
                    }
                }
                catch
                {
                    // 清理失败不影响后续流程
                }
            }

            _aiFormations.Clear();
            _aiTeamsFilled.Clear();
            _aiTeamsFailed = false;
        }

        // ────────────────────────── 刷兵点分散 ──────────────────────────

        /// <summary>
        /// 把 SpawnComponent 的刷兵点行为换成同心环分散版（只影响热身期）；原版会按阶段 new 新实例，
        /// 所以每帧校验，被换掉就重装。
        /// </summary>
        private void EnsureSpreadBehavior()
        {
            if (!WarmupBotsConfig.SpreadSpawnPositions || _spreadDisabled || _spawnComponent == null)
            {
                return;
            }

            SpawnFrameBehaviorBase current;
            try
            {
                current = _spawnComponent.SpawnFrameBehavior;
            }
            catch (Exception e)
            {
                WarmupBotsConfig.ReportError("get_SpawnFrameBehavior", e);
                return;
            }

            if (current == null)
            {
                return;
            }

            // 已经是我们的分散行为：记下来，什么都不用做。
            if (IsSpreadBehavior(current))
            {
                _spreadBehavior = current;
                return;
            }

            SpawnFrameBehaviorBase replacement;
            bool isFfa;

            if (current is FFASpawnFrameBehavior)
            {
                var ffa = new SpreadFfaSpawnFrameBehavior();
                ffa.Configure(WarmupBotsConfig.SpawnSpreadRadius, WarmupBotsConfig.SpawnSpreadSpacing);
                replacement = ffa;
                isFfa = true;
            }
            else if (current is FlagDominationSpawnFrameBehavior)
            {
                var dom = new SpreadSpawnFrameBehavior();
                dom.Configure(WarmupBotsConfig.SpawnSpreadRadius, WarmupBotsConfig.SpawnSpreadSpacing);
                replacement = dom;
                isFfa = false;
            }
            else
            {
                _spreadDisabled = true;
                WarmupBotsConfig.Log("跳过刷兵位置分散: 当前 SpawnFrameBehavior="
                    + current.GetType().Name + "（既不是 FFA 也不是 FlagDomination，保持原版行为）");
                return;
            }

            try
            {
                // SetNewSpawnFrameBehavior 内部会调用 Initialize()（填充 spawnpoint 列表）
                _spawnComponent.SetNewSpawnFrameBehavior(replacement);

                _savedSpawnFrameBehavior = current;
                _spreadBehavior = replacement;
                _spreadWasFfa = isFfa;
                _spreadInstallCount++;

                int slots = isFfa
                    ? ((SpreadFfaSpawnFrameBehavior)replacement).SlotCount
                    : ((SpreadSpawnFrameBehavior)replacement).SlotCount;

                if (_spreadInstallCount <= 3)
                {
                    WarmupBotsConfig.Log("已启用热身期刷兵位置分散(" + (isFfa ? "FFA" : "FlagDomination")
                        + "): 半径=" + WarmupBotsConfig.SpawnSpreadRadius
                        + "m 间距=" + WarmupBotsConfig.SpawnSpreadSpacing
                        + "m 格点=" + slots
                        + "（回合开始/原版换行为时自动还原）");
                }
            }
            catch (Exception e)
            {
                _spreadDisabled = true;
                WarmupBotsConfig.ReportError("SetNewSpawnFrameBehavior", e);
                WarmupBotsConfig.Log("刷兵位置分散启用失败，继续使用原版刷兵点（不影响补兵）");
            }
        }

        private static bool IsSpreadBehavior(SpawnFrameBehaviorBase behavior)
        {
            return behavior is SpreadSpawnFrameBehavior || behavior is SpreadFfaSpawnFrameBehavior;
        }

        private void RestoreSpreadBehavior()
        {
            if (_spreadBehavior == null)
            {
                return;
            }

            try
            {
                // 只有当前还是我们装的那个实例才还原，避免把原版（或以后版本）替换掉的行为覆盖掉。
                if (_spawnComponent != null
                    && ReferenceEquals(_spawnComponent.SpawnFrameBehavior, _spreadBehavior))
                {
                    // 兜底：保存的实例可能丢了，按原阶段新建一个原版行为，避免把“分散”留在正式回合。
                    SpawnFrameBehaviorBase target = _savedSpawnFrameBehavior;
                    if (target == null)
                    {
                        target = _spreadWasFfa
                            ? (SpawnFrameBehaviorBase)new FFASpawnFrameBehavior()
                            : new FlagDominationSpawnFrameBehavior();
                    }

                    _spawnComponent.SetNewSpawnFrameBehavior(target);
                    WarmupBotsConfig.Log("已还原原版 SpawnFrameBehavior（" + target.GetType().Name + "）");
                }
            }
            catch (Exception e)
            {
                WarmupBotsConfig.ReportError("RestoreSpreadBehavior", e);
            }
            finally
            {
                _spreadBehavior = null;
                _savedSpawnFrameBehavior = null;
            }
        }

        // ────────────────────────── 诊断日志 ──────────────────────────

        /// <summary>每 5 秒打一条状态，便于只看日志判断有没有生效（需 LogSpawn=true）。</summary>
        private void LogStatusPeriodically(MultiplayerGameType gameType, int botsPerFormation)
        {
            if (!WarmupBotsConfig.LogSpawn)
            {
                return;
            }

            float now = 0f;
            try
            {
                if (Mission != null)
                {
                    now = Mission.CurrentTime;
                }
            }
            catch
            {
                // 忽略
            }

            if (now < _nextStatusLogTime)
            {
                return;
            }

            _nextStatusLogTime = now + 5f;

            int humanPeers = 0;
            int withFormation = 0;
            List<NetworkCommunicator> peers = GameNetwork.NetworkPeers;
            if (peers != null)
            {
                for (int i = 0; i < peers.Count; i++)
                {
                    NetworkCommunicator networkPeer = peers[i];
                    if (networkPeer == null || !networkPeer.IsSynchronized || networkPeer.IsServerPeer)
                    {
                        continue;
                    }

                    MissionPeer peer = networkPeer.GetComponent<MissionPeer>();
                    if (peer == null)
                    {
                        continue;
                    }

                    humanPeers++;
                    if (peer.ControlledFormation != null)
                    {
                        withFormation++;
                    }
                }
            }

            WarmupBotsConfig.Log("状态: 模式=" + gameType
                + " 每阵型人数=" + botsPerFormation
                + " 真人=" + humanPeers
                + " 已有阵型=" + withFormation
                + " WarmupComponent已置空=" + _warmupComponentNulled
                + " 位置分散=" + (_spreadBehavior != null ? "开" : "关")
                + " | " + DescribeTeams());
        }

        private string DescribeTeams()
        {
            var builder = new System.Text.StringBuilder();
            try
            {
                if (Mission == null)
                {
                    return "no-mission";
                }

                foreach (Team team in Mission.Teams)
                {
                    if (team == null || team.Side == BattleSideEnum.None)
                    {
                        continue;
                    }

                    builder.Append(team.Side).Append('[');

                    var formations = team.FormationsIncludingEmpty;
                    if (formations != null)
                    {
                        for (int i = 0; i < formations.Count; i++)
                        {
                            Formation formation = formations[i];
                            if (formation == null || formation.CountOfUnits == 0)
                            {
                                continue;
                            }

                            builder.Append(formation.FormationIndex)
                                .Append('=')
                                .Append(formation.CountOfUnits)
                                .Append(' ');
                        }
                    }

                    builder.Append("] ");
                }
            }
            catch
            {
                return "describe-failed";
            }

            return builder.Length == 0 ? "(无单位)" : builder.ToString();
        }

        private void ClearReservations()
        {
            for (int i = 0; i < _reserved.Count; i++)
            {
                try
                {
                    Formation formation = _reserved[i].Formation;
                    if (formation != null && formation.CountOfUnits == 0 && formation.PlayerOwner == null)
                    {
                        formation.ContainsAgentVisuals = false;
                    }
                }
                catch
                {
                    // 清理失败不影响后续流程
                }
            }

            _reserved.Clear();
            _sergeantSynced.Clear();
        }
    }
}
