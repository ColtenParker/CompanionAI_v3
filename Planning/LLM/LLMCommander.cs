// Planning/LLM/LLMCommander.cs
using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using Newtonsoft.Json.Linq;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Core;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Settings;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Planning.LLM
{
    public class CommanderDirective
    {
        public int FocusTarget = -1;

        public string Formation = "balanced";

        public string Synergy = "";

        public string Narration = "";

        public string EncounterType = "normal";

        public bool IsDefault => FocusTarget == -1
            && (Formation == "balanced" || string.IsNullOrEmpty(Formation))
            && string.IsNullOrEmpty(Synergy)
            && EncounterType == "normal";

        public static CommanderDirective Parse(string response, int enemyCount)
        {
            var d = new CommanderDirective();
            if (string.IsNullOrEmpty(response)) return d;

            response = response.Trim();

            int start = response.IndexOf('{');
            int end = response.LastIndexOf('}');
            if (start < 0 || end <= start) return d;

            string jsonPart = response.Substring(start, end - start + 1);
            try
            {
                var json = JObject.Parse(jsonPart);

                var ftToken = json["focus_target"];
                if (ftToken != null)
                {
                    int ft;
                    try
                    {
                        ft = ftToken.Value<int>();
                    }
                    catch
                    {
                        if (!int.TryParse(ftToken.ToString(), out ft)) ft = -1;
                    }
                    d.FocusTarget = (ft >= 0 && ft < enemyCount) ? ft : -1;
                }

                // formation
                var fmToken = json["formation"];
                if (fmToken != null)
                {
                    string fm = fmToken.ToString().Trim().ToLowerInvariant();
                    if (fm == "aggressive" || fm == "defensive" || fm == "balanced")
                        d.Formation = fm;
                }

                // synergy
                var synToken = json["synergy"];
                if (synToken != null)
                {
                    string syn = synToken.ToString().Trim();
                    if (syn.Length <= 40)
                        d.Synergy = syn;
                }

                // encounter_type
                var etToken = json["encounter_type"];
                if (etToken != null)
                {
                    string et = etToken.ToString().Trim().ToLowerInvariant();
                    if (et == "normal" || et == "cleanup" || et == "horde"
                        || et == "elite" || et == "boss" || et == "ambush")
                        d.EncounterType = et;
                }

                // narration
                var narToken = json["narration"];
                if (narToken != null)
                {
                    string nar = narToken.ToString().Trim();
                    if (nar.Length <= 200)
                        d.Narration = nar;
                }
            }
            catch (Exception ex)
            {
                Log.Planning.Error(ex, $"[LLMCommander] Parse failed");
            }

            return d;
        }

        public override string ToString()
        {
            if (IsDefault) return "CommanderDirective(default)";
            string s = $"CommanderDirective(enc={EncounterType}, focus={FocusTarget}, form={Formation}, syn={Synergy})";
            if (!string.IsNullOrEmpty(Narration))
                s += $" \"{Narration}\"";
            return s;
        }
    }

    public static class LLMCommander
    {
        private static bool _isCommanding;

        public static bool IsCommanding => _isCommanding;

        public static long LastCommanderTimeMs { get; private set; }

        private const int COMMANDER_TIMEOUT_SECONDS = 30;

        private static readonly StringBuilder _sbSystem = new StringBuilder(256);
        private static readonly StringBuilder _sbUser = new StringBuilder(1024);

        private static string _cachedSystemMsg;

        public static void Reset()
        {
            _isCommanding = false;
        }

        // ═══════════════════════════════════════════════════════════
        // Public API
        // ═══════════════════════════════════════════════════════════

        public static IEnumerator Command(
            List<Situation> allySituations,
            TeamBlackboard blackboard,
            int enemyCount,
            Action<CommanderDirective> onResult)
        {
            if (_isCommanding)
            {
                Log.Planning.Info("[LLMCommander] Already commanding — fallback to default");
                onResult?.Invoke(new CommanderDirective());
                yield break;
            }

            if (allySituations == null || allySituations.Count == 0 || enemyCount == 0)
            {
                onResult?.Invoke(new CommanderDirective());
                yield break;
            }

            _isCommanding = true;
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();

            try
            {
                string systemMsg, userMsg;
                try
                {
                    systemMsg = BuildSystemMessage();
                    userMsg = BuildUserMessage(allySituations, blackboard);
                }
                catch (Exception msgEx)
                {
                    Log.Planning.Warn($"[LLMCommander] Message build failed: {msgEx.Message}");
                    _isCommanding = false;
                    onResult?.Invoke(new CommanderDirective());
                    yield break;
                }

                string model = LLMHttpClient.ResolveModel();
                var requestBody = LLMHttpClient.BuildChatRequest(
                    model: model,
                    systemMsg: systemMsg,
                    userMsg: userMsg,
                    numPredict: 150,
                    temperature: 0f,
                    think: false,
                    keepAlive: -1);

                string baseUrl = Main.Settings?.MachineSpirit?.ApiUrl;
                if (string.IsNullOrEmpty(baseUrl)) baseUrl = "http://localhost:11434";

                int userChars = userMsg?.Length ?? 0;
                Log.Planning.Debug($"[LLMCommander] → {LLMHttpClient.NormalizeBaseUrl(baseUrl)}/api/chat, model={model}, allies={allySituations.Count}, enemies={enemyCount}, userMsg={userChars}ch (~{userChars / 4}tok)");

                LLMHttpClient.Response response = default(LLMHttpClient.Response);
                yield return LLMHttpClient.PostChatAsync(
                    baseUrl, requestBody, COMMANDER_TIMEOUT_SECONDS,
                    r => response = r);

                CommanderDirective directive;
                if (response.Success)
                {
                    LLMDiagnostics.RecordCombatSuccess();
                    string raw = response.RawJson ?? "";
                    Log.Planning.Debug($"[LLMCommander] Raw ({raw.Length} chars): {Truncate(raw, 300)}");
                    string content = LLMHttpClient.ExtractContent(raw);
                    directive = CommanderDirective.Parse(content, enemyCount);
                    stopwatch.Stop();
                    LastCommanderTimeMs = stopwatch.ElapsedMilliseconds;
                    Log.Planning.Info($"[LLMCommander] {directive} ({LastCommanderTimeMs}ms)");
                }
                else
                {
                    stopwatch.Stop();
                    LastCommanderTimeMs = stopwatch.ElapsedMilliseconds;
                    directive = new CommanderDirective();
                    string errorText = response.WasTimeout
                        ? "Commander timeout exceeded"
                        : $"HTTP {response.HttpStatusCode}: {response.ErrorMessage}";
                    Log.Planning.Info($"[LLMCommander] Failed: {errorText} — default directive ({LastCommanderTimeMs}ms)");
                    LLMDiagnostics.RecordCombatFailure("LLMCommander", response.ErrorMessage,
                        response.HttpStatusCode, response.WasTimeout, baseUrl, model);
                }

                onResult?.Invoke(directive);
            }
            finally
            {
                _isCommanding = false;
                if (stopwatch.IsRunning) stopwatch.Stop();
            }
        }

        // ═══════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════

        private static string BuildSystemMessage()
        {
            if (_cachedSystemMsg != null) return _cachedSystemMsg;

            _sbSystem.Clear();
            _sbSystem.Append("You are a team tactical commander for a squad in turn-based combat.\n");
            _sbSystem.Append("Given the full battlefield summary, output a team directive as JSON.\n");
            _sbSystem.Append("Keys:\n");
            _sbSystem.Append("  encounter_type: \"normal\"|\"cleanup\"|\"horde\"|\"elite\"|\"boss\"|\"ambush\"\n");
            _sbSystem.Append("    cleanup=weak scattered, horde=many weaker, elite=few strong, boss=single big threat, ambush=disadvantaged\n");
            _sbSystem.Append("  narration: 1-2 sentence tactical brief — shared with each unit's scorer to align team strategy\n");
            _sbSystem.Append("  focus_target: int (-1=no override, enemy index if team should converge)\n");
            _sbSystem.Append("Example: {\"encounter_type\":\"boss\",\"narration\":\"Boss shield active this turn — debuff first, save AoE for phase 2. Tank holds aggro.\",\"focus_target\":0}\n");
            _sbSystem.Append("Output ONLY the JSON. Nothing else.");

            _cachedSystemMsg = _sbSystem.ToString();
            return _cachedSystemMsg;
        }

        private static string BuildUserMessage(List<Situation> allySituations, TeamBlackboard blackboard)
        {
            _sbUser.Clear();

            _sbUser.Append("TEAM:\n");
            for (int i = 0; i < allySituations.Count; i++)
            {
                var sit = allySituations[i];
                if (sit?.Unit == null) continue;

                string name = sit.Unit.CharacterName;
                var role = sit.CharacterSettings?.Role ?? AIRole.Auto;
                if (role == AIRole.Auto)
                    role = (AIRole)Analysis.RoleDetector.DetectOptimalRole(sit.Unit);

                string roleAbbr;
                switch (role)
                {
                    case AIRole.Tank: roleAbbr = "Tank"; break;
                    case AIRole.Support: roleAbbr = "Sup"; break;
                    case AIRole.Overseer: roleAbbr = "Ovr"; break;
                    default: roleAbbr = "DPS"; break;
                }

                _sbUser.Append(name).Append(',').Append(roleAbbr);
                _sbUser.Append(",HP").Append((int)sit.HPPercent);
                if (sit.HPPercent < 30f) _sbUser.Append('!');
                _sbUser.Append(",AP").Append((int)sit.CurrentAP);
                _sbUser.Append('\n');
            }

            Situation refSit = null;
            for (int i = 0; i < allySituations.Count; i++)
            {
                if (allySituations[i]?.Enemies != null && allySituations[i].Enemies.Count > 0)
                { refSit = allySituations[i]; break; }
            }

            if (refSit != null)
            {
                _sbUser.Append("ENEMIES:\n");
                int count = System.Math.Min(refSit.Enemies.Count, 8);
                for (int i = 0; i < count; i++)
                {
                    var enemy = refSit.Enemies[i];
                    if (enemy == null || enemy.LifeState.IsDead) continue;
                    _sbUser.Append(i).Append(':').Append(enemy.CharacterName);
                    float hp = CombatCache.GetHPPercent(enemy);
                    _sbUser.Append(",HP").Append((int)hp);
                    if (hp < 20f) _sbUser.Append(",FIN");
                    _sbUser.Append('\n');
                }
            }

            if (blackboard != null)
            {
                int round = Kingmaker.Game.Instance?.TurnController?.CombatRound ?? 1;
                _sbUser.Append("STATS:");
                _sbUser.Append(" round=").Append(round);
                _sbUser.Append(" confidence=").Append(blackboard.TeamConfidence.ToString("F1"));
                _sbUser.Append(" tactic=").Append(blackboard.CurrentTactic);
                _sbUser.Append(" momentum=").Append(blackboard.KillMomentum.ToString("F1"));
                _sbUser.Append(" dmgRatio=").Append(blackboard.DamageRatio.ToString("F1"));
                _sbUser.Append('\n');
            }

            var memory = blackboard?.TacticalMemoryContext;
            if (!string.IsNullOrEmpty(memory))
                _sbUser.Append(memory).Append('\n');

            return _sbUser.ToString();
        }

        // ═══════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════

        private static string Truncate(string s, int maxLen)
        {
            if (string.IsNullOrEmpty(s)) return "(null)";
            return s.Length <= maxLen ? s : s.Substring(0, maxLen) + "...";
        }
    }
}
