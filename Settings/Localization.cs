using System.Collections.Generic;

namespace CompanionAI_v3.Settings
{
    /// <summary>
    /// Localization system
    /// </summary>
    public static class Localization
    {
        public static Language CurrentLanguage { get; set; } = Language.English;

        private static readonly Dictionary<string, Dictionary<Language, string>> Strings = new()
        {
            // Header
            ["Title"] = new() {
                { Language.English, "Companion AI v4.0 - TurnPlanner System" },
                { Language.Russian, "ИИ Компаньонов v4.0 - Система TurnPlanner" },
                { Language.Japanese, "仲間AI v4.0 - TurnPlannerシステム" },
                { Language.Chinese, "同伴AI v4.0 - TurnPlanner系统" }
            },
            ["Subtitle"] = new() {
                { Language.English, "Complete AI replacement with TurnPlanner architecture" },
                { Language.Russian, "Полная замена ИИ на архитектуру TurnPlanner" },
                { Language.Japanese, "TurnPlannerアーキテクチャによる完全なAI置換" },
                { Language.Chinese, "基于TurnPlanner架构的完整AI替代" }
            },

            // Global Settings
            ["GlobalSettings"] = new() {
                { Language.English, "Global Settings" },
                { Language.Russian, "Общие настройки" },
                { Language.Japanese, "グローバル設定" },
                { Language.Chinese, "全局设置" }
            },
            ["EnableDebugLogging"] = new() {
                { Language.English, "Enable Debug Logging" },
                { Language.Russian, "Включить отладочный журнал" },
                { Language.Japanese, "デバッグログを有効化" },
                { Language.Chinese, "启用调试日志" }
            },
            ["ShowAIDecisionLog"] = new() {
                { Language.English, "Show AI Decision Log" },
                { Language.Russian, "Показать журнал решений ИИ" },
                { Language.Japanese, "AI判断ログを表示" },
                { Language.Chinese, "显示AI决策日志" }
            },
            ["EnableAISpeech"] = new() {
                { Language.English, "Enable AI Speech Bubbles" },
                { Language.Russian, "Включить реплики ИИ" },
                { Language.Japanese, "AIセリフ吹き出しを有効化" },
                { Language.Chinese, "启用AI对话气泡" }
            },
            ["EnableVictoryBark"] = new() {
                { Language.English, "Victory Bark" },
                { Language.Russian, "Возглас победы" },
                { Language.Japanese, "勝利の叫び" },
                { Language.Chinese, "胜利欢呼" }
            },

            // ★ v3.20.2: Debug & Diagnostics 섹션
            ["DebugDiagnostics"] = new() {
                { Language.English, "Debug & Diagnostics" },
                { Language.Russian, "Отладка и диагностика" },
                { Language.Japanese, "デバッグ & 診断" },
                { Language.Chinese, "调试与诊断" }
            },
            ["DebugDiagnosticsDesc"] = new() {
                { Language.English, "Developer tools for inspecting AI behavior. Not required for normal gameplay." },
                { Language.Russian, "Инструменты для анализа ИИ. Не требуются для обычной игры." },
                { Language.Japanese, "AI動作分析のための開発者ツール。通常プレイには不要です。" },
                { Language.Chinese, "用于检查AI行为的开发者工具。正常游戏无需使用。" }
            },
            ["EnableCombatReport"] = new() {
                { Language.English, "Combat Report (JSON)" },
                { Language.Russian, "Боевой отчёт (JSON)" },
                { Language.Japanese, "戦闘レポート (JSON)" },
                { Language.Chinese, "战斗报告 (JSON)" }
            },
            ["EnableCombatReportDesc"] = new() {
                { Language.English, "Records AI decision-making each turn for post-battle analysis. Updated live during combat.\nOutput: [UMM folder]\\CompanionAI_v3\\combat_reports\\current_combat.json" },
                { Language.Russian, "Записывает решения ИИ каждый ход для анализа. Обновляется в реальном времени.\nВывод: [папка UMM]\\CompanionAI_v3\\combat_reports\\current_combat.json" },
                { Language.Japanese, "各ターンのAI判断根拠をJSONに記録。戦闘中リアルタイム更新。\n保存先: [UMMフォルダ]\\CompanionAI_v3\\combat_reports\\current_combat.json" },
                { Language.Chinese, "每回合记录AI决策依据为JSON。战斗中实时更新。\n输出: [UMM文件夹]\\CompanionAI_v3\\combat_reports\\current_combat.json" }
            },

            // === ★ v3.48.0: Tactical Narrator 설정 ===
            ["EnableDecisionOverlay"] = new() {
                { Language.English, "Tactical Narrator" },
                { Language.Russian, "Тактический рассказчик" },
                { Language.Japanese, "タクティカルナレーター" },
                { Language.Chinese, "战术旁白" }
            },
            ["EnableDecisionOverlayDesc"] = new() {
                { Language.English, "Show companion dialogue at turn start — each character narrates the battlefield situation and their plan in their own personality" },
                { Language.Russian, "Показывать реплики компаньонов в начале хода — каждый персонаж описывает ситуацию и план в своём стиле" },
                { Language.Japanese, "ターン開始時に仲間の台詞を表示 — 各キャラが戦場状況と計画を自分の個性で語ります" },
                { Language.Chinese, "回合开始时显示同伴对话——每个角色以自己的个性描述战场形势和作战计划" }
            },
            ["EnableLLMVisualOverlay"] = new() {
                { Language.English, "AI Visual Overlay" },
                { Language.Russian, "Визуальное наложение ИИ" },
                { Language.Japanese, "AI ビジュアルオーバーレイ" },
                { Language.Chinese, "AI 视觉叠加" }
            },
            ["EnableLLMVisualOverlayDesc"] = new() {
                { Language.English, "Show threat ranking and action preview icons on the battlefield — visualizes AI's tactical thinking. Works regardless of LLM; priority target marker appears only when LLM Judge is active." },
                { Language.Russian, "Отображение рейтинга угроз и предпросмотра действий — визуализирует тактику ИИ. Работает без LLM; маркер приоритетной цели появляется только при активном LLM Judge." },
                { Language.Japanese, "戦場上に脅威ランキングとアクションプレビューを表示 — AI の戦術思考を可視化。LLM 無効時でも動作。優先ターゲットマーカーは LLM Judge 有効時のみ。" },
                { Language.Chinese, "在战场上显示威胁排名和动作预览——可视化 AI 的战术思考。LLM 禁用时仍可工作；优先目标标记仅在 LLM Judge 启用时显示。" }
            },
            ["OverlayScale"] = new() {
                { Language.English, "Overlay Size" },
                { Language.Russian, "Размер оверлея" },
                { Language.Japanese, "オーバーレイサイズ" },
                { Language.Chinese, "覆盖层大小" }
            },

            ["EnableAlliedNPCAI"] = new() {
                { Language.English, "Allied NPC AI (Experimental)" },
                { Language.Russian, "AI союзников NPC (эксперим.)" },
                { Language.Japanese, "NPC味方AI制御 (実験的)" },
                { Language.Chinese, "友方NPC AI（实验性）" }
            },
            ["EnableAlliedNPCAIDesc"] = new() {
                { Language.English, "Apply CompanionAI to non-party ally units (e.g. BodyGuard mod). May conflict with the originating mod's AI." },
                { Language.Russian, "Применить AI к союзным NPC вне группы (напр. мод BodyGuard). Возможен конфликт с AI мода-источника." },
                { Language.Japanese, "非パーティの味方NPC（BodyGuardモッド等）にAIを適用。元モッドのAIと競合する可能性あり。" },
                { Language.Chinese, "对非队伍友方NPC应用AI（如BodyGuard模组）。可能与原模组AI冲突。" }
            },
            ["EnableShipCombatAI"] = new() {
                { Language.English, "Ship Combat AI (Experimental)" },
                { Language.Russian, "AI в космическом бою (эксперим.)" },
                { Language.Japanese, "宇宙戦闘AI制御 (実験的)" },
                { Language.Chinese, "舰船战斗AI（实验性）" }
            },
            ["EnableShipCombatAIDesc"] = new() {
                { Language.English, "Auto-control your ship in space combat using the game's built-in ship AI." },
                { Language.Russian, "Автоуправление кораблём с помощью встроенного ИИ игры." },
                { Language.Japanese, "ゲーム内蔵の艦船AIで宇宙戦闘を自動制御。" },
                { Language.Chinese, "使用游戏内置舰船AI自动控制太空战斗。" }
            },

            ["ReloadDialogue"] = new() {
                { Language.English, "Reload Dialogue JSON" },
                { Language.Russian, "Перезагрузить JSON реплик" },
                { Language.Japanese, "セリフJSON再読み込み" },
                { Language.Chinese, "重新加载对话JSON" }
            },
            ["Language"] = new() {
                { Language.English, "Language" },
                { Language.Russian, "Язык" },
                { Language.Japanese, "言語" },
                { Language.Chinese, "语言" }
            },

            // Party Members
            ["PartyMembers"] = new() {
                { Language.English, "Party Members" },
                { Language.Russian, "Члены группы" },
                { Language.Japanese, "パーティメンバー" },
                { Language.Chinese, "队伍成员" }
            },
            ["AI"] = new() {
                { Language.English, "AI" },
                { Language.Russian, "ИИ" },
                { Language.Japanese, "AI" },
                { Language.Chinese, "AI" }
            },
            ["Character"] = new() {
                { Language.English, "Character" },
                { Language.Russian, "Персонаж" },
                { Language.Japanese, "キャラクター" },
                { Language.Chinese, "角色" }
            },
            ["Role"] = new() {
                { Language.English, "Role" },
                { Language.Russian, "Роль" },
                { Language.Japanese, "役割" },
                { Language.Chinese, "职责" }
            },
            ["Range"] = new() {
                { Language.English, "Range" },
                { Language.Russian, "Дальность" },
                { Language.Japanese, "射程" },
                { Language.Chinese, "射程" }
            },
            ["NoCharacters"] = new() {
                { Language.English, "No characters available. Load a save game first." },
                { Language.Russian, "Нет доступных персонажей. Сначала загрузите сохранение." },
                { Language.Japanese, "利用可能なキャラクターがいません。先にセーブデータを読み込んでください。" },
                { Language.Chinese, "没有可用角色。请先加载存档。" }
            },

            // Combat Role
            ["CombatRole"] = new() {
                { Language.English, "Combat Role" },
                { Language.Russian, "Боевая роль" },
                { Language.Japanese, "戦闘役割" },
                { Language.Chinese, "战斗职责" }
            },
            ["CombatRoleDesc"] = new() {
                { Language.English, "How should this character behave in combat?" },
                { Language.Russian, "Как этот персонаж должен вести себя в бою?" },
                { Language.Japanese, "このキャラクターは戦闘でどう行動しますか？" },
                { Language.Chinese, "该角色在战斗中应如何行动？" }
            },

            // Role names
            ["Role_Auto"] = new() {
                { Language.English, "Auto" },
                { Language.Russian, "Авто" },
                { Language.Japanese, "自動" },
                { Language.Chinese, "自动" }
            },
            ["Role_Tank"] = new() {
                { Language.English, "Tank" },
                { Language.Russian, "Танк" },
                { Language.Japanese, "タンク" },
                { Language.Chinese, "坦克" }
            },
            ["Role_DPS"] = new() {
                { Language.English, "DPS" },
                { Language.Russian, "Урон" },
                { Language.Japanese, "DPS" },
                { Language.Chinese, "输出" }
            },
            ["Role_Support"] = new() {
                { Language.English, "Support" },
                { Language.Russian, "Поддержка" },
                { Language.Japanese, "サポート" },
                { Language.Chinese, "辅助" }
            },
            ["Role_Overseer"] = new() {  // ★ v3.7.91
                { Language.English, "Overseer" },
                { Language.Russian, "Надзиратель" },
                { Language.Japanese, "オーバーシアー" },
                { Language.Chinese, "监督者" }
            },

            // Role descriptions
            ["RoleDesc_Auto"] = new() {
                { Language.English, "Automatically detects optimal role based on character abilities.\n• Has Taunt/Defense → Tank\n• Has Finisher/Heroic Act → DPS\n• Has Ally Heal/Buff → Support" },
                { Language.Russian, "Автоматически определяет оптимальную роль по способностям.\n• Есть Провокация/Защита → Танк\n• Есть Добивание/Героический акт → Урон\n• Есть Лечение/Баффы союзников → Поддержка" },
                { Language.Japanese, "キャラクターの能力に基づき最適な役割を自動検出します。\n• 挑発/防御スキルあり → タンク\n• フィニッシャー/英雄的行動あり → DPS\n• 味方回復/バフあり → サポート" },
                { Language.Chinese, "根据角色技能自动检测最佳职责。\n• 拥有嘲讽/防御 → 坦克\n• 拥有终结技/英勇行动 → 输出\n• 拥有治疗/增益 → 辅助" }
            },
            ["RoleDesc_Tank"] = new() {
                { Language.English, "Frontline fighter. Draws enemy attention, uses defensive skills, protects allies." },
                { Language.Russian, "Боец первой линии. Привлекает внимание врагов, использует защитные навыки, защищает союзников." },
                { Language.Japanese, "前衛戦士。敵の注意を引き、防御スキルを使用し、味方を守ります。" },
                { Language.Chinese, "前线战士。吸引敌方注意力，使用防御技能，保护队友。" }
            },
            ["RoleDesc_DPS"] = new() {
                { Language.English, "Damage dealer. Focuses on killing enemies quickly, prioritizes low HP targets." },
                { Language.Russian, "Наносит урон. Сосредоточен на быстром уничтожении врагов, приоритет — цели с низким HP." },
                { Language.Japanese, "ダメージディーラー。敵の素早い撃破に集中し、低HPの敵を優先攻撃。" },
                { Language.Chinese, "伤害输出。专注快速消灭敌人，优先攻击低血量目标。" }
            },
            ["RoleDesc_Support"] = new() {
                { Language.English, "Team supporter. Prioritizes buffs/debuffs, heals allies, avoids front line." },
                { Language.Russian, "Поддержка команды. Приоритет — баффы/дебаффы, лечение союзников, избегает передовой." },
                { Language.Japanese, "チームサポーター。バフ/デバフを優先し、味方を回復、前線を避けます。" },
                { Language.Chinese, "团队辅助。优先增益/减益，治疗队友，避免前线战斗。" }
            },
            // ★ v3.7.91: Overseer role description
            ["RoleDesc_Overseer"] = new() {
                { Language.English, "Familiar master. Uses pets as primary damage source, activates Momentum before Warp Relay, retreats within familiar ability range." },
                { Language.Russian, "Мастер фамильяра. Использует питомцев как основной источник урона, активирует Импульс перед Варп-ретранслятором, отступает в пределах дальности способностей фамильяра." },
                { Language.Japanese, "ファミリアマスター。ペットを主力ダメージ源として使用し、ワープリレー前にモメンタムを発動、ファミリアスキル射程内に退避。" },
                { Language.Chinese, "使魔大师。以宠物作为主要伤害来源，在亚空间中继前激活动量，在使魔技能射程内后撤。" }
            },

            // Range Preference
            ["RangePreference"] = new() {
                { Language.English, "Range Preference" },
                { Language.Russian, "Предпочтение дальности" },
                { Language.Japanese, "射程の好み" },
                { Language.Chinese, "射程偏好" }
            },
            ["RangePreferenceDesc"] = new() {
                { Language.English, "How does this character prefer to engage enemies?" },
                { Language.Russian, "Как этот персонаж предпочитает вступать в бой?" },
                { Language.Japanese, "このキャラクターはどのように敵と交戦しますか？" },
                { Language.Chinese, "该角色偏好何种方式与敌交战？" }
            },

            // Range preference names
            ["Range_Adaptive"] = new() {
                { Language.English, "Adaptive" },
                { Language.Russian, "Адаптивный" },
                { Language.Japanese, "適応型" },
                { Language.Chinese, "自适应" }
            },
            ["Range_PreferMelee"] = new() {
                { Language.English, "Melee" },
                { Language.Russian, "Ближний бой" },
                { Language.Japanese, "近接" },
                { Language.Chinese, "近战" }
            },
            ["Range_PreferRanged"] = new() {
                { Language.English, "Ranged" },
                { Language.Russian, "Дальний бой" },
                { Language.Japanese, "遠距離" },
                { Language.Chinese, "远程" }
            },

            // Range preference descriptions
            ["RangeDesc_Adaptive"] = new() {
                { Language.English, "Uses whatever weapon/skill is already in range. Minimizes unnecessary movement." },
                { Language.Russian, "Использует оружие/навыки в пределах текущей дальности. Минимизирует лишние перемещения." },
                { Language.Japanese, "射程内の武器/スキルを使用。不要な移動を最小化します。" },
                { Language.Chinese, "使用射程内的武器/技能。最小化不必要的移动。" }
            },
            ["RangeDesc_PreferMelee"] = new() {
                { Language.English, "Actively moves toward enemies for close combat. Best for melee fighters." },
                { Language.Russian, "Активно сближается с врагами для ближнего боя. Лучше всего для бойцов ближнего боя." },
                { Language.Japanese, "積極的に敵に接近して白兵戦。近接戦闘員に最適。" },
                { Language.Chinese, "主动接近敌人进行近战。最适合近战角色。" }
            },
            ["RangeDesc_PreferRanged"] = new() {
                { Language.English, "Keeps safe distance from enemies. Prioritizes ranged attacks over melee." },
                { Language.Russian, "Держит безопасную дистанцию от врагов. Приоритет — дальние атаки." },
                { Language.Japanese, "敵から安全な距離を維持。近接より遠距離攻撃を優先。" },
                { Language.Chinese, "与敌人保持安全距离。优先远程攻击而非近战。" }
            },

            // ★ v3.2.30: Kill Simulator
            ["UseKillSimulator"] = new() {
                { Language.English, "Use Kill Simulator" },
                { Language.Russian, "Симулятор убийств" },
                { Language.Japanese, "キルシミュレーター使用" },
                { Language.Chinese, "使用击杀模拟器" }
            },
            ["UseKillSimulatorDesc"] = new() {
                { Language.English, "Simulates multi-ability combinations to find confirmed kills.\nSlightly increases processing time but improves kill efficiency." },
                { Language.Russian, "Симулирует комбинации способностей для подтверждённых убийств.\nНемного увеличивает время обработки, но повышает эффективность." },
                { Language.Japanese, "複数能力の組み合わせをシミュレートして確実なキルを探します。\n処理時間がわずかに増加しますが、キル効率が向上します。" },
                { Language.Chinese, "模拟多技能组合以寻找确定击杀。\n略微增加处理时间但提高击杀效率。" }
            },

            // ★ v3.3.00: AOE Optimization
            ["UseAoEOptimization"] = new() {
                { Language.English, "Use AOE Optimization" },
                { Language.Russian, "Оптимизация AOE" },
                { Language.Japanese, "AOE最適化を使用" },
                { Language.Chinese, "使用AOE优化" }
            },
            ["UseAoEOptimizationDesc"] = new() {
                { Language.English, "Detect enemy clusters for optimal AOE targeting.\nSlightly increases processing time but improves AOE efficiency." },
                { Language.Russian, "Обнаруживает скопления врагов для оптимального наведения AOE.\nНемного увеличивает время обработки, но повышает эффективность AOE." },
                { Language.Japanese, "敵の密集を検出してAOEの最適な位置を特定します。\n処理時間がわずかに増加しますが、AOE効率が向上します。" },
                { Language.Chinese, "检测敌方集群以优化AOE瞄准。\n略微增加处理时间但提高AOE效率。" }
            },

            // ★ v3.4.00: Predictive Movement
            ["UsePredictiveMovement"] = new() {
                { Language.English, "Use Predictive Movement" },
                { Language.Russian, "Предиктивное движение" },
                { Language.Japanese, "予測移動を使用" },
                { Language.Chinese, "使用预测移动" }
            },
            ["UsePredictiveMovementDesc"] = new() {
                { Language.English, "Predict enemy movement to select safer positions.\nConsiders where enemies can move next turn." },
                { Language.Russian, "Предсказывает движение врагов для выбора более безопасных позиций.\nУчитывает, куда враги могут переместиться в следующий ход." },
                { Language.Japanese, "敵の移動を予測してより安全な位置を選択します。\n次のターンに敵が移動できる位置を考慮します。" },
                { Language.Chinese, "预测敌方移动以选择更安全的位置。\n考虑敌人下回合可能移动到的位置。" }
            },
            // ★ v3.9.72: Weapon Set Rotation
            ["EnableWeaponSetRotation"] = new() {
                { Language.English, "Enable Weapon Set Rotation" },
                { Language.Russian, "Ротация комплектов оружия" },
                { Language.Japanese, "武器セットローテーション" },
                { Language.Chinese, "启用武器组轮换" }
            },
            ["EnableWeaponSetRotationDesc"] = new() {
                { Language.English, "Use both weapon sets in a single turn.\nSwitches weapons (0 AP) to use attacks from the alternate set.\n⚠️ This feature is under development and may not work as intended." },
                { Language.Russian, "Использовать оба комплекта оружия за один ход.\nПереключает оружие (0 AP) для атак из альтернативного комплекта.\n⚠️ Эта функция находится в разработке и может работать не так, как задумано." },
                { Language.Japanese, "1ターンで両方の武器セットを使用します。\n武器切替(0 AP)で代替セットの攻撃を活用します。\n⚠️ この機能は開発中であり、意図した通りに動作しない場合があります。" },
                { Language.Chinese, "在单回合内使用两套武器组。\n切换武器(0 AP)以使用备用武器组的攻击。\n⚠️ 此功能正在开发中，可能无法按预期工作。" }
            },

            ["TabAdvanced"] = new() {
                { Language.English, "Advanced" },
                { Language.Russian, "Дополнительно" },
                { Language.Japanese, "詳細" },
                { Language.Chinese, "高级" }
            },

            ["LLMCombatAIActive"] = new() {
                { Language.English, "LLM is responding — combat AI is using it." },
                { Language.Russian, "LLM отвечает — боевой ИИ его использует." },
                { Language.Japanese, "LLM は応答中 — 戦闘AIが使用しています。" },
                { Language.Chinese, "LLM 响应正常 — 战斗AI正在使用。" }
            },
            ["LLMCombatAIFallback"] = new() {
                { Language.English, "using heuristics instead" },
                { Language.Russian, "используется эвристика" },
                { Language.Japanese, "ヒューリスティックで代替中" },
                { Language.Chinese, "改用启发式规则" }
            },

            ["FinishLowHPEnemies"] = new() {
                { Language.English, "Prioritize Finishing Blows" },
                { Language.Russian, "Приоритет добивания" },
                { Language.Japanese, "とどめ優先" },
                { Language.Chinese, "优先补刀" }
            },
            ["FinishLowHPEnemiesDesc"] = new() {
                { Language.English, "ON (default): strongly prefers enemies that can be killed this turn.\nOFF: reduces that preference, so high-threat or high-HP enemies (bosses) get targeted more often.\nTurn this off for missions where only the boss matters." },
                { Language.Russian, "ВКЛ (по умолчанию): сильно предпочитает врагов, которых можно убить в этот ход.\nВЫКЛ: снижает этот приоритет, чаще атакуя опасных или живучих врагов (боссов).\nОтключите для миссий, где важен только босс." },
                { Language.Japanese, "オン(既定): このターンで確実に倒せる敵を強く優先します。\nオフ: その優先度を下げ、脅威度や体力の高い敵(ボス)を狙いやすくなります。\nボスのみが重要な任務ではオフにしてください。" },
                { Language.Chinese, "开启(默认)：强烈优先本回合可击杀的敌人。\n关闭：降低该优先级，更常攻击高威胁或高生命值的敌人(首领)。\n仅需击杀首领的任务请关闭。" }
            },

            // ★ Phase 3: LLM-as-Judge
            ["EnableLLMJudge"] = new() {
                { Language.English, "LLM Judge" },
                { Language.Russian, "LLM Судья" },
                { Language.Japanese, "LLMジャッジ" },
                { Language.Chinese, "LLM裁判" }
            },
            ["EnableLLMJudgeDesc"] = new() {
                { Language.English, "Use LLM to select the best plan from multiple candidates.\nRequires Ollama running locally. Adds ~1s per turn." },
                { Language.Russian, "Использовать LLM для выбора лучшего плана из нескольких кандидатов.\nТребуется локально запущенный Ollama. Добавляет ~1с за ход." },
                { Language.Japanese, "LLMを使用して複数の候補プランから最適なプランを選択します。\nOllamaのローカル実行が必要。ターンあたり約1秒追加。" },
                { Language.Chinese, "使用LLM从多个候选方案中选择最佳方案。\n需要本地运行Ollama。每回合增加约1秒。" }
            },

            // ★ v3.5.13: Advanced Settings UI
            ["AdvancedSettings"] = new() {
                { Language.English, "Advanced Settings" },
                { Language.Russian, "Расширенные настройки" },
                { Language.Japanese, "詳細設定" },
                { Language.Chinese, "高级设置" }
            },
            ["AdvancedWarning"] = new() {
                { Language.English, "⚠️ Changing these values may negatively affect AI behavior. Use with caution." },
                { Language.Russian, "⚠️ Изменение этих значений может негативно повлиять на поведение ИИ. Используйте с осторожностью." },
                { Language.Japanese, "⚠️ これらの値を変更するとAIの動作に悪影響を与える可能性があります。注意して使用してください。" },
                { Language.Chinese, "⚠️ 更改这些值可能会对AI行为产生负面影响。请谨慎使用。" }
            },
            ["ResetToDefault"] = new() {
                { Language.English, "Reset to Default" },
                { Language.Russian, "Сбросить по умолчанию" },
                { Language.Japanese, "デフォルトにリセット" },
                { Language.Chinese, "重置为默认" }
            },
            // ★ v3.110.11: MinSafeDistance 로컬라이제이션 삭제 (WeaponRangeProfile 자동 계산으로 대체).
            ["HealAtHPPercent"] = new() {
                { Language.English, "Heal at HP%" },
                { Language.Russian, "Лечить при HP%" },
                { Language.Japanese, "回復開始HP%" },
                { Language.Chinese, "治疗触发HP%" }
            },
            ["HealAtHPPercentDesc"] = new() {
                { Language.English, "Start healing allies when their HP falls below this percentage" },
                { Language.Russian, "Начать лечение союзников, когда их HP падает ниже этого процента" },
                { Language.Japanese, "味方のHPがこの割合以下になったら回復を開始" },
                { Language.Chinese, "队友HP降至此百分比以下时开始治疗" }
            },
            // ★ v3.110.11: MinEnemiesForAoE 로컬라이제이션 삭제 (AIConfig.AoE.MinClusterSize로 중앙집중).

            // ★ v3.5.20: Performance Settings
            ["PerformanceSettings"] = new() {
                { Language.English, "Performance Settings" },
                { Language.Russian, "Настройки производительности" },
                { Language.Japanese, "パフォーマンス設定" },
                { Language.Chinese, "性能设置" }
            },
            ["PerformanceWarning"] = new() {
                { Language.English, "⚠️ Lower values = faster but less accurate AI. Higher values = smarter but slower." },
                { Language.Russian, "⚠️ Меньшие значения = быстрее, но менее точный ИИ. Большие = умнее, но медленнее." },
                { Language.Japanese, "⚠️ 低い値 = 速いが不正確なAI。高い値 = 賢いが遅い。" },
                { Language.Chinese, "⚠️ 较低的值 = 更快但AI不太精确。较高的值 = 更智能但更慢。" }
            },
            ["MaxEnemiesToAnalyze"] = new() {
                { Language.English, "Max Enemies to Analyze" },
                { Language.Russian, "Макс. анализируемых врагов" },
                { Language.Japanese, "最大分析敵数" },
                { Language.Chinese, "最大分析敌人数" }
            },
            ["MaxEnemiesToAnalyzeDesc"] = new() {
                { Language.English, "How many enemies to evaluate when predicting threats.\nMore = accurate threat prediction, but slower.\n(Affects: Movement safety, retreat decisions)" },
                { Language.Russian, "Сколько врагов анализировать при прогнозе угроз.\nБольше = точнее прогноз, но медленнее.\n(Влияет: безопасность движения, решения об отступлении)" },
                { Language.Japanese, "脅威予測時に分析する最大敵数。\n多いほど脅威予測が正確ですが遅くなります。\n（影響: 移動安全性、撤退判断）" },
                { Language.Chinese, "预测威胁时分析的最大敌人数。\n越多=威胁预测越准确，但更慢。\n（影响：移动安全性、撤退决策）" }
            },
            ["MaxPositionsToEvaluate"] = new() {
                { Language.English, "Max Positions to Evaluate" },
                { Language.Russian, "Макс. оцениваемых позиций" },
                { Language.Japanese, "最大評価位置数" },
                { Language.Chinese, "最大评估位置数" }
            },
            ["MaxPositionsToEvaluateDesc"] = new() {
                { Language.English, "How many positions to check for optimal AOE placement.\nMore = better AOE targeting, but slower.\n(Affects: AOE ability targeting)" },
                { Language.Russian, "Сколько позиций проверять для оптимального размещения AOE.\nБольше = точнее наведение AOE, но медленнее.\n(Влияет: наведение AOE способностей)" },
                { Language.Japanese, "AOE最適配置のチェック位置数。\n多いほどAOEターゲティングが正確ですが遅くなります。\n（影響: AOE能力のターゲティング）" },
                { Language.Chinese, "检查AOE最佳放置的最大位置数。\n越多=AOE瞄准越好，但更慢。\n（影响：AOE技能瞄准）" }
            },
            ["MaxClusters"] = new() {
                { Language.English, "Max Enemy Clusters" },
                { Language.Russian, "Макс. скоплений врагов" },
                { Language.Japanese, "最大敵クラスター数" },
                { Language.Chinese, "最大敌方集群数" }
            },
            ["MaxClustersDesc"] = new() {
                { Language.English, "How many enemy groups to track for AOE opportunities.\nMore = finds more AOE chances, but slower.\n(Affects: AOE ability decisions)" },
                { Language.Russian, "Сколько групп врагов отслеживать для AOE возможностей.\nБольше = находит больше шансов для AOE, но медленнее.\n(Влияет: решения по AOE способностям)" },
                { Language.Japanese, "AOE機会のために追跡する敵グループ数。\n多いほどAOE機会を多く発見しますが遅くなります。\n（影響: AOE能力の判断）" },
                { Language.Chinese, "追踪AOE机会的最大敌方群组数。\n越多=发现更多AOE机会，但更慢。\n（影响：AOE技能决策）" }
            },
            ["MaxTilesPerEnemy"] = new() {
                { Language.English, "Max Tiles per Enemy" },
                { Language.Russian, "Макс. тайлов на врага" },
                { Language.Japanese, "敵あたり最大タイル数" },
                { Language.Chinese, "每个敌人最大格数" }
            },
            ["MaxTilesPerEnemyDesc"] = new() {
                { Language.English, "Movement tiles to analyze per enemy for threat prediction.\nMore = precise threat zones, but slower.\n(Affects: Predictive movement, safe positioning)" },
                { Language.Russian, "Тайлы движения для анализа на врага при прогнозе угроз.\nБольше = точнее зоны угроз, но медленнее.\n(Влияет: предиктивное движение, безопасное позиционирование)" },
                { Language.Japanese, "脅威予測のために敵ごとに分析する移動タイル数。\n多いほど脅威ゾーンが精密ですが遅くなります。\n（影響: 予測移動、安全な位置取り）" },
                { Language.Chinese, "每个敌人用于威胁预测的移动格数。\n越多=威胁区域越精确，但更慢。\n（影响：预测移动、安全定位）" }
            },
            ["ResetPerformanceToDefault"] = new() {
                { Language.English, "Reset Performance to Default" },
                { Language.Russian, "Сбросить настройки производительности" },
                { Language.Japanese, "パフォーマンス設定をリセット" },
                { Language.Chinese, "重置性能设置为默认" }
            },

            // ★ v3.8.12: AOE Settings
            ["AoESettings"] = new() {
                { Language.English, "AOE Settings" },
                { Language.Russian, "Настройки AOE" },
                { Language.Japanese, "AOE設定" },
                { Language.Chinese, "AOE设置" }
            },
            ["AoEWarning"] = new() {
                { Language.English, "⚠️ Controls how AI handles AOE abilities that may hit allies." },
                { Language.Russian, "⚠️ Управляет обработкой ИИ AOE способностей, которые могут задеть союзников." },
                { Language.Japanese, "⚠️ 味方に当たる可能性のあるAOE能力のAI処理方法を制御します。" },
                { Language.Chinese, "⚠️ 控制AI如何处理可能命中友方的AOE技能。" }
            },
            ["MaxPlayerAlliesHit"] = new() {
                { Language.English, "Max Allies in AOE" },
                { Language.Russian, "Макс. союзников в AOE" },
                { Language.Japanese, "AOE内最大味方数" },
                { Language.Chinese, "AOE内最大友方数" }
            },
            // ★ v3.8.94: 설명 업데이트 — 모든 AoE 타입 통합, 허용 범위 내 감점 없음
            ["MaxPlayerAlliesHitDesc"] = new() {
                { Language.English, "Maximum number of allies allowed in ALL AOE areas (self-AoE, melee AoE, ranged AoE).\n0 = Never hit allies, 1 = Allow 1 ally, 2 = Allow 2, 3 = Allow 3.\nWithin limit = fully allowed (no penalty)." },
                { Language.Russian, "Максимальное количество союзников во ВСЕХ зонах AOE (собственная, ближняя, дальняя).\n0 = Никогда не задевать, 1 = Допустимо 1, 2 = Допустимо 2, 3 = Допустимо 3.\nВ пределах лимита = полностью разрешено (без штрафа)." },
                { Language.Japanese, "全AOE範囲（自己AOE、近接AOE、遠距離AOE）内の許容最大味方数。\n0 = 味方に絶対当てない、1 = 1人許容、2 = 2人許容、3 = 3人許容。\n許容範囲内 = ペナルティなしで完全許可。" },
                { Language.Chinese, "所有AOE范围（自身AOE、近战AOE、远程AOE）内允许的最大友方数量。\n0 = 绝不命中友方，1 = 允许1人，2 = 允许2人，3 = 允许3人。\n在限额内 = 完全允许（无惩罚）。" }
            },
            ["ResetAoEToDefault"] = new() {
                { Language.English, "Reset AOE to Default" },
                { Language.Russian, "Сбросить настройки AOE" },
                { Language.Japanese, "AOE設定をリセット" },
                { Language.Chinese, "重置AOE设置为默认" }
            },

            // ★ v3.16.2: aiconfig.json 전체 설정 UI 노출
            // ═══════════════════════════════════════════════════
            // 상위 그룹: AI 로직 설정
            // ═══════════════════════════════════════════════════
            ["LogicSettings"] = new() {
                { Language.English, "⚠ AI Logic Settings" },
                { Language.Russian, "⚠ Настройки логики ИИ" },
                { Language.Japanese, "⚠ AIロジック設定" },
                { Language.Chinese, "⚠ AI逻辑设置" }
            },
            ["LogicSettingsWarning"] = new() {
                { Language.English, "⚠️ WARNING: These are internal AI decision parameters.\nChanging values without understanding may cause unpredictable AI behavior.\nUse Reset buttons to restore defaults if issues occur." },
                { Language.Russian, "⚠️ ВНИМАНИЕ: Это внутренние параметры решений ИИ.\nИзменение без понимания может вызвать непредсказуемое поведение ИИ.\nИспользуйте кнопки сброса для восстановления значений по умолчанию." },
                { Language.Japanese, "⚠️ 警告：AI内部の意思決定パラメータです。\n理解なく変更すると予測不能なAI動作が発生する可能性があります。\n問題が発生した場合はリセットボタンでデフォルトに復元してください。" },
                { Language.Chinese, "⚠️ 警告：这些是AI内部决策参数。\n不了解的情况下修改可能导致AI行为不可预测。\n出现问题时请使用重置按钮恢复默认值。" }
            },
            // ★ v3.18.8: 통합 리셋 버튼
            ["ResetAllLogicToDefault"] = new() {
                { Language.English, "Reset ALL Logic Settings to Default" },
                { Language.Russian, "Сбросить ВСЕ настройки логики" },
                { Language.Japanese, "AIロジック設定を全てリセット" },
                { Language.Chinese, "重置所有AI逻辑设置为默认" }
            },
            ["ResetAllLogicConfirm"] = new() {
                { Language.English, "All AI logic settings have been reset to defaults." },
                { Language.Russian, "Все настройки логики ИИ сброшены." },
                { Language.Japanese, "全てのAIロジック設定がリセットされました。" },
                { Language.Chinese, "所有AI逻辑设置已重置为默认值。" }
            },

            // ═══════════════════════════════════════════════════
            // 전투 임계값 (Threshold Settings)
            // ═══════════════════════════════════════════════════
            ["ThresholdSettings"] = new() {
                { Language.English, "Combat Thresholds" },
                { Language.Russian, "Боевые пороги" },
                { Language.Japanese, "戦闘閾値設定" },
                { Language.Chinese, "战斗阈值设置" }
            },
            ["ThresholdWarning"] = new() {
                { Language.English, "⚠️ Controls when AI triggers heals, buffs, retreats, and finishers. Changes apply immediately." },
                { Language.Russian, "⚠️ Управляет моментами лечения, баффов, отступлений и добиваний ИИ. Изменения применяются немедленно." },
                { Language.Japanese, "⚠️ AIが回復・バフ・撤退・トドメを実行するタイミングを制御します。変更は即座に適用。" },
                { Language.Chinese, "⚠️ 控制AI何时触发治疗、增益、撤退和终结。更改立即生效。" }
            },
            ["ResetThresholdToDefault"] = new() {
                { Language.English, "Reset Thresholds to Default" },
                { Language.Russian, "Сбросить пороги" },
                { Language.Japanese, "閾値をリセット" },
                { Language.Chinese, "重置阈值为默认" }
            },
            ["EmergencyHealHP"] = new() {
                { Language.English, "Emergency Heal HP%" },
                { Language.Russian, "Экстренное лечение HP%" },
                { Language.Japanese, "緊急回復HP%" },
                { Language.Chinese, "紧急治疗HP%" }
            },
            ["EmergencyHealHPDesc"] = new() {
                { Language.English, "Below this HP%, trigger emergency heal first.\nHigher = heal earlier, Lower = prioritize attacks" },
                { Language.Russian, "Ниже этого HP% — экстренное лечение.\nВыше = лечить раньше, Ниже = приоритет атак" },
                { Language.Japanese, "このHP%以下で緊急回復を優先実行。\n高い=早めに回復、低い=攻撃優先" },
                { Language.Chinese, "HP低于此百分比时优先紧急治疗。\n越高=越早治疗，越低=优先攻击" }
            },
            ["HealPriorityHP"] = new() {
                { Language.English, "Heal Priority HP%" },
                { Language.Russian, "Приоритет лечения HP%" },
                { Language.Japanese, "回復優先HP%" },
                { Language.Chinese, "治疗优先HP%" }
            },
            ["HealPriorityHPDesc"] = new() {
                { Language.English, "Prioritize healing allies below this HP%.\nHigher = heal more often, Lower = attack more" },
                { Language.Russian, "Приоритет лечения союзников ниже этого HP%.\nВыше = чаще лечить, Ниже = больше атаковать" },
                { Language.Japanese, "このHP%以下の味方を回復優先。\n高い=回復頻度増、低い=攻撃優先" },
                { Language.Chinese, "优先治疗HP低于此百分比的友方。\n越高=治疗更频繁，越低=更多攻击" }
            },
            ["FinisherTargetHP"] = new() {
                { Language.English, "Finisher Target HP%" },
                { Language.Russian, "HP% для добивания" },
                { Language.Japanese, "トドメ対象HP%" },
                { Language.Chinese, "终结目标HP%" }
            },
            ["FinisherTargetHPDesc"] = new() {
                { Language.English, "Prioritize finishing enemies below this HP%.\nHigher = more aggressive finishers" },
                { Language.Russian, "Добивать врагов ниже этого HP%.\nВыше = агрессивнее добивания" },
                { Language.Japanese, "敵HPがこれ以下ならトドメ優先。\n高い=より積極的なトドメ" },
                { Language.Chinese, "优先终结HP低于此百分比的敌人。\n越高=终结越积极" }
            },
            ["SkipBuffBelowHP"] = new() {
                { Language.English, "Skip Buff Below HP%" },
                { Language.Russian, "Пропуск баффов ниже HP%" },
                { Language.Japanese, "バフスキップHP%" },
                { Language.Chinese, "低HP跳过增益%" }
            },
            ["SkipBuffBelowHPDesc"] = new() {
                { Language.English, "Skip buffs when own HP is below this %.\nHigher = less buffing, more survival focus" },
                { Language.Russian, "Пропускать баффы при HP ниже этого %.\nВыше = меньше баффов, больше выживания" },
                { Language.Japanese, "自分のHPがこの%以下ならバフスキップ。\n高い=バフ控えめ、生存優先" },
                { Language.Chinese, "自身HP低于此百分比时跳过增益。\n越高=增益越少，更注重生存" }
            },
            ["PreAttackBuffMinHP"] = new() {
                { Language.English, "Pre-Attack Buff Min HP%" },
                { Language.Russian, "Мин. HP% для предатакового баффа" },
                { Language.Japanese, "攻撃前バフ最小HP%" },
                { Language.Chinese, "攻击前增益最低HP%" }
            },
            ["PreAttackBuffMinHPDesc"] = new() {
                { Language.English, "Only use pre-attack buffs above this HP%.\nHigher = only buff when safe" },
                { Language.Russian, "Использовать предатаковые баффы только выше этого HP%.\nВыше = баффы только в безопасности" },
                { Language.Japanese, "このHP%以上でのみ攻撃前バフ使用。\n高い=安全時のみバフ" },
                { Language.Chinese, "仅在HP高于此百分比时使用攻击前增益。\n越高=仅在安全时增益" }
            },
            ["SelfDamageMinHP"] = new() {
                { Language.English, "Self-Damage Min HP%" },
                { Language.Russian, "Мин. HP% для самоповреждения" },
                { Language.Japanese, "自傷スキル最小HP%" },
                { Language.Chinese, "自伤技能最低HP%" }
            },
            ["SelfDamageMinHPDesc"] = new() {
                { Language.English, "Min HP% to use self-damaging skills (Blade Dance etc).\nHigher = more cautious" },
                { Language.Russian, "Мин. HP% для навыков с самоповреждением.\nВыше = осторожнее" },
                { Language.Japanese, "自傷スキル(ブレードダンス等)使用最小HP%。\n高い=より慎重に使用" },
                { Language.Chinese, "使用自伤技能(刃之舞等)的最低HP%。\n越高=越谨慎" }
            },
            ["DesperatePhaseHP"] = new() {
                { Language.English, "Desperate Phase (Team HP%)" },
                { Language.Russian, "Критическая фаза (HP% команды)" },
                { Language.Japanese, "絶望モード(チームHP%)" },
                { Language.Chinese, "危急阶段（团队HP%）" }
            },
            ["DesperatePhaseHPDesc"] = new() {
                { Language.English, "Team avg HP% below this = desperate mode (defense priority).\nHigher = enter defensive mode earlier" },
                { Language.Russian, "Средний HP% команды ниже этого = критическая фаза (приоритет защиты).\nВыше = раньше перейти в защиту" },
                { Language.Japanese, "チーム平均HP%がこれ以下=絶望モード(防御優先)。\n高い=早めに防御モード移行" },
                { Language.Chinese, "团队平均HP%低于此值=危急模式（防御优先）。\n越高=越早进入防御模式" }
            },
            ["DesperateSelfHP"] = new() {
                { Language.English, "Desperate Phase (Self HP%)" },
                { Language.Russian, "Критическая фаза (свой HP%)" },
                { Language.Japanese, "絶望モード(自分HP%)" },
                { Language.Chinese, "危急阶段（自身HP%）" }
            },
            ["DesperateSelfHPDesc"] = new() {
                { Language.English, "Own HP% below this = desperate mode.\nHigher = play safer earlier" },
                { Language.Russian, "Свой HP% ниже этого = критическая фаза.\nВыше = раньше играть осторожнее" },
                { Language.Japanese, "自分HP%がこれ以下=絶望モード。\n高い=早めに防御的行動" },
                { Language.Chinese, "自身HP%低于此值=危急模式。\n越高=越早采取保守行动" }
            },
            ["CfgSafeDistance"] = new() {
                { Language.English, "Safe Distance (tiles)" },
                { Language.Russian, "Безопасная дистанция (тайлы)" },
                { Language.Japanese, "安全距離(タイル)" },
                { Language.Chinese, "安全距离（格）" }
            },
            ["CfgSafeDistanceDesc"] = new() {
                { Language.English, "Safe distance for ranged characters (tiles).\nHigher = retreat further from enemies" },
                { Language.Russian, "Безопасная дистанция для стрелков (тайлы).\nВыше = дальше отступать от врагов" },
                { Language.Japanese, "遠距離キャラの安全距離(タイル)。\n高い=敵からより遠くに撤退" },
                { Language.Chinese, "远程角色的安全距离（格）。\n越高=撤退到更远处" }
            },
            ["DangerDistance"] = new() {
                { Language.English, "Danger Distance (tiles)" },
                { Language.Russian, "Опасная дистанция (тайлы)" },
                { Language.Japanese, "危険距離(タイル)" },
                { Language.Chinese, "危险距离（格）" }
            },
            ["DangerDistanceDesc"] = new() {
                { Language.English, "Enemies within this distance = danger.\nHigher = more cautious positioning" },
                { Language.Russian, "Враги в этом радиусе = опасность.\nВыше = осторожнее позиционирование" },
                { Language.Japanese, "この距離内の敵=危険判定。\n高い=より慎重な位置取り" },
                { Language.Chinese, "此距离内的敌人=危险。\n越高=定位越谨慎" }
            },
            ["OneHitKillRatio"] = new() {
                { Language.English, "One-Hit Kill Ratio" },
                { Language.Russian, "Коэффициент убийства с одного удара" },
                { Language.Japanese, "一撃キル比率" },
                { Language.Chinese, "一击必杀比率" }
            },
            ["OneHitKillRatioDesc"] = new() {
                { Language.English, "Damage/HP ratio for one-hit kill detection.\nLower = more aggressive kill attempts" },
                { Language.Russian, "Соотношение урона/HP для обнаружения одного удара.\nНиже = агрессивнее попытки убийства" },
                { Language.Japanese, "ダメージ/HP比率による一撃キル判定。\n低い=より積極的なキル試行" },
                { Language.Chinese, "伤害/HP比率用于一击必杀检测。\n越低=击杀尝试越积极" }
            },
            ["TwoHitKillRatio"] = new() {
                { Language.English, "Two-Hit Kill Ratio" },
                { Language.Russian, "Коэффициент убийства с двух ударов" },
                { Language.Japanese, "二撃キル比率" },
                { Language.Chinese, "两击击杀比率" }
            },
            ["TwoHitKillRatioDesc"] = new() {
                { Language.English, "Damage/HP ratio for two-hit kill detection.\nLower = more aggressive" },
                { Language.Russian, "Соотношение урона/HP для убийства двумя ударами.\nНиже = агрессивнее" },
                { Language.Japanese, "ダメージ/HP比率による二撃キル判定。\n低い=より積極的" },
                { Language.Chinese, "伤害/HP比率用于两击击杀检测。\n越低=越积极" }
            },
            ["CleanupEnemyCount"] = new() {
                { Language.English, "Cleanup Enemy Count" },
                { Language.Russian, "Кол-во врагов для фазы зачистки" },
                { Language.Japanese, "掃討段階敵数" },
                { Language.Chinese, "扫荡阶段敌人数" }
            },
            ["CleanupEnemyCountDesc"] = new() {
                { Language.English, "When enemies ≤ this = cleanup phase (less buffing, more attacks).\nHigher = enter cleanup earlier" },
                { Language.Russian, "Когда врагов ≤ этого = фаза зачистки (меньше баффов, больше атак).\nВыше = раньше начать зачистку" },
                { Language.Japanese, "残り敵がこれ以下=掃討段階(バフ減、攻撃集中)。\n高い=早めに掃討モード" },
                { Language.Chinese, "敌人数量不超过此值=扫荡阶段（减少增益，更多攻击）。\n越高=越早进入扫荡" }
            },
            ["OpeningPhaseMinAP"] = new() {
                { Language.English, "Opening Phase Min AP" },
                { Language.Russian, "Мин. AP для начальной фазы" },
                { Language.Japanese, "開幕最小AP" },
                { Language.Chinese, "开局阶段最低AP" }
            },
            ["OpeningPhaseMinAPDesc"] = new() {
                { Language.English, "Min AP for opening phase buffs on first turn.\nHigher = need more AP to use opening buffs" },
                { Language.Russian, "Мин. AP для баффов начальной фазы.\nВыше = нужно больше AP для начальных баффов" },
                { Language.Japanese, "開幕バフ使用に必要な最小AP。\n高い=開幕バフ条件が厳しい" },
                { Language.Chinese, "首回合开局增益所需最低AP。\n越高=开局增益条件越严格" }
            },
            ["LowThreatHP"] = new() {
                { Language.English, "Low Threat HP%" },
                { Language.Russian, "HP% низкой угрозы" },
                { Language.Japanese, "低脅威HP%" },
                { Language.Chinese, "低威胁HP%" }
            },
            ["LowThreatHPDesc"] = new() {
                { Language.English, "Enemies below this HP% have reduced threat.\nHigher = ignore more wounded enemies" },
                { Language.Russian, "Враги ниже этого HP% менее опасны.\nВыше = игнорировать больше раненых" },
                { Language.Japanese, "敵HPがこれ以下なら脅威度低下。\n高い=負傷した敵をより無視" },
                { Language.Chinese, "HP低于此百分比的敌人威胁降低。\n越高=忽略更多受伤敌人" }
            },

            // ═══════════════════════════════════════════════════
            // 위협 평가 (Threat Evaluation)
            // ═══════════════════════════════════════════════════
            ["ThreatSettings"] = new() {
                { Language.English, "Threat Evaluation" },
                { Language.Russian, "Оценка угроз" },
                { Language.Japanese, "脅威評価" },
                { Language.Chinese, "威胁评估" }
            },
            ["ThreatWarning"] = new() {
                { Language.English, "⚠️ Controls how AI evaluates which enemies are most dangerous. Changes apply immediately." },
                { Language.Russian, "⚠️ Управляет оценкой ИИ наиболее опасных врагов. Изменения применяются немедленно." },
                { Language.Japanese, "⚠️ AIがどの敵が最も危険かを評価する方法を制御します。変更は即座に適用。" },
                { Language.Chinese, "⚠️ 控制AI如何评估哪些敌人最危险。更改立即生效。" }
            },
            ["ResetThreatToDefault"] = new() {
                { Language.English, "Reset Threat to Default" },
                { Language.Russian, "Сбросить оценку угроз" },
                { Language.Japanese, "脅威評価をリセット" },
                { Language.Chinese, "重置威胁评估为默认" }
            },
            ["LethalityWeight"] = new() {
                { Language.English, "Lethality Weight" },
                { Language.Russian, "Вес летальности" },
                { Language.Japanese, "致死性ウェイト" },
                { Language.Chinese, "致命性权重" }
            },
            ["LethalityWeightDesc"] = new() {
                { Language.English, "Weight for enemy HP-based threat.\nHigher = full HP enemies seen as more threatening" },
                { Language.Russian, "Вес угрозы по HP врага.\nВыше = враги с полным HP опаснее" },
                { Language.Japanese, "敵HP基準の脅威度ウェイト。\n高い=満HPの敵がより脅威的" },
                { Language.Chinese, "基于敌方HP的威胁权重。\n越高=满血敌人被视为更具威胁" }
            },
            ["ProximityWeight"] = new() {
                { Language.English, "Proximity Weight" },
                { Language.Russian, "Вес близости" },
                { Language.Japanese, "近接性ウェイト" },
                { Language.Chinese, "接近度权重" }
            },
            ["ProximityWeightDesc"] = new() {
                { Language.English, "Weight for distance-based threat.\nHigher = closer enemies seen as more threatening" },
                { Language.Russian, "Вес угрозы по расстоянию.\nВыше = ближайшие враги опаснее" },
                { Language.Japanese, "距離基準の脅威度ウェイト。\n高い=近い敵がより脅威的" },
                { Language.Chinese, "基于距离的威胁权重。\n越高=近距离敌人被视为更具威胁" }
            },
            ["HealerRoleBonus"] = new() {
                { Language.English, "Healer Role Bonus" },
                { Language.Russian, "Бонус за хилера" },
                { Language.Japanese, "ヒーラーボーナス" },
                { Language.Chinese, "治疗者加成" }
            },
            ["HealerRoleBonusDesc"] = new() {
                { Language.English, "Extra threat for enemy healers.\nHigher = prioritize killing enemy healers" },
                { Language.Russian, "Доп. угроза от вражеских хилеров.\nВыше = приоритет убийства хилеров" },
                { Language.Japanese, "敵ヒーラーの追加脅威度。\n高い=敵ヒーラー優先撃破" },
                { Language.Chinese, "敌方治疗者的额外威胁。\n越高=优先击杀敌方治疗者" }
            },
            ["CasterRoleBonus"] = new() {
                { Language.English, "Caster Role Bonus" },
                { Language.Russian, "Бонус за кастера" },
                { Language.Japanese, "キャスターボーナス" },
                { Language.Chinese, "施法者加成" }
            },
            ["CasterRoleBonusDesc"] = new() {
                { Language.English, "Extra threat for enemy casters.\nHigher = prioritize killing enemy casters" },
                { Language.Russian, "Доп. угроза от вражеских кастеров.\nВыше = приоритет убийства кастеров" },
                { Language.Japanese, "敵キャスターの追加脅威度。\n高い=敵キャスター優先撃破" },
                { Language.Chinese, "敌方施法者的额外威胁。\n越高=优先击杀敌方施法者" }
            },
            ["RangedWeaponBonus"] = new() {
                { Language.English, "Ranged Weapon Bonus" },
                { Language.Russian, "Бонус за дальнобойное" },
                { Language.Japanese, "遠距離武器ボーナス" },
                { Language.Chinese, "远程武器加成" }
            },
            ["RangedWeaponBonusDesc"] = new() {
                { Language.English, "Extra threat for enemies with ranged weapons.\nHigher = prioritize ranged enemies" },
                { Language.Russian, "Доп. угроза от врагов с дальнобойным оружием.\nВыше = приоритет дальнобойных" },
                { Language.Japanese, "遠距離武器持ち敵の追加脅威度。\n高い=遠距離敵優先" },
                { Language.Chinese, "持远程武器敌人的额外威胁。\n越高=优先远程敌人" }
            },
            ["ThreatMaxDistance"] = new() {
                { Language.English, "Threat Max Distance (tiles)" },
                { Language.Russian, "Макс. дистанция угрозы (тайлы)" },
                { Language.Japanese, "脅威最大距離(タイル)" },
                { Language.Chinese, "威胁最大距离（格）" }
            },
            ["ThreatMaxDistanceDesc"] = new() {
                { Language.English, "Max distance for threat evaluation. Enemies beyond this are ignored.\nHigher = consider more distant enemies" },
                { Language.Russian, "Макс. дистанция для оценки угроз. Дальше = игнорировать.\nВыше = учитывать более далёких врагов" },
                { Language.Japanese, "脅威評価の最大距離。これ以上の敵は無視。\n高い=遠い敵も脅威として考慮" },
                { Language.Chinese, "威胁评估的最大距离。超出此距离的敌人被忽略。\n越高=考虑更远处的敌人" }
            },

            // ═══════════════════════════════════════════════════
            // AoE 세부 설정 (확장)
            // ═══════════════════════════════════════════════════
            ["EnemyHitScore"] = new() {
                { Language.English, "Enemy Hit Score" },
                { Language.Russian, "Очки за попадание по врагу" },
                { Language.Japanese, "敵命中基本スコア" },
                { Language.Chinese, "敌方命中基础分" }
            },
            ["EnemyHitScoreDesc"] = new() {
                { Language.English, "Base score per enemy hit by AoE.\nHigher = AI uses AoE more aggressively" },
                { Language.Russian, "Базовые очки за каждого поражённого врага.\nВыше = ИИ агрессивнее использует AOE" },
                { Language.Japanese, "AoEで敵1体あたりの基本スコア。\n高い=AoEをより積極的に使用" },
                { Language.Chinese, "AoE命中每个敌人的基础分。\n越高=AI更积极使用AoE" }
            },
            ["PlayerAllyPenaltyMult"] = new() {
                { Language.English, "Ally Penalty Multiplier" },
                { Language.Russian, "Множитель штрафа за союзников" },
                { Language.Japanese, "味方被弾ペナルティ倍率" },
                { Language.Chinese, "友方惩罚倍率" }
            },
            ["PlayerAllyPenaltyMultDesc"] = new() {
                { Language.English, "Penalty multiplier when AoE hits allies.\nHigher = avoid hitting allies more" },
                { Language.Russian, "Множитель штрафа при попадании AOE по союзникам.\nВыше = больше избегать попаданий" },
                { Language.Japanese, "AoEが味方に当たる時のペナルティ倍率。\n高い=味方被弾をより回避" },
                { Language.Chinese, "AoE命中友方时的惩罚倍率。\n越高=更避免命中友方" }
            },
            ["NpcAllyPenaltyMult"] = new() {
                { Language.English, "NPC Ally Penalty Multiplier" },
                { Language.Russian, "Множитель штрафа за NPC" },
                { Language.Japanese, "NPC味方ペナルティ倍率" },
                { Language.Chinese, "NPC友方惩罚倍率" }
            },
            ["NpcAllyPenaltyMultDesc"] = new() {
                { Language.English, "Penalty multiplier when AoE hits NPC allies.\nHigher = protect NPCs more" },
                { Language.Russian, "Множитель штрафа при попадании по NPC союзникам.\nВыше = больше защищать NPC" },
                { Language.Japanese, "AoEがNPC味方に当たる時のペナルティ倍率。\n高い=NPC味方保護強化" },
                { Language.Chinese, "AoE命中NPC友方时的惩罚倍率。\n越高=更保护NPC" }
            },
            ["CasterSelfPenaltyMult"] = new() {
                { Language.English, "Caster Self Penalty" },
                { Language.Russian, "Штраф за самопопадание" },
                { Language.Japanese, "キャスター自己被弾倍率" },
                { Language.Chinese, "施法者自伤惩罚" }
            },
            ["CasterSelfPenaltyMultDesc"] = new() {
                { Language.English, "Penalty multiplier when caster hits self with AoE.\nHigher = avoid self-damage more" },
                { Language.Russian, "Множитель штрафа при самопопадании AOE.\nВыше = больше избегать самоповреждения" },
                { Language.Japanese, "キャスターが自身のAoEに当たる時のペナルティ倍率。\n高い=自傷をより回避" },
                { Language.Chinese, "施法者被自身AoE命中时的惩罚倍率。\n越高=更避免自伤" }
            },
            ["CfgMinClusterSize"] = new() {
                { Language.English, "Min Cluster Size" },
                { Language.Russian, "Мин. размер скопления" },
                { Language.Japanese, "最小クラスターサイズ" },
                { Language.Chinese, "最小集群大小" }
            },
            ["CfgMinClusterSizeDesc"] = new() {
                { Language.English, "Min enemies in a group for AoE targeting.\nMinimum 2 — single-enemy AoE is not supported" },
                { Language.Russian, "Мин. врагов в группе для наведения AOE.\nМинимум 2 — AOE по одиночной цели не поддерживается" },
                { Language.Japanese, "AoEターゲティング有効クラスター最小敵数。\n最小2 — 単体敵へのAoEは非対応" },
                { Language.Chinese, "AoE瞄准有效集群的最少敌人数。\n最小为2 — 不支持对单个敌人使用AoE" }
            },
            ["ClusterNpcAllyPenalty"] = new() {
                { Language.English, "Cluster NPC Ally Penalty" },
                { Language.Russian, "Штраф за NPC в скоплении" },
                { Language.Japanese, "クラスターNPCペナルティ" },
                { Language.Chinese, "集群NPC友方惩罚" }
            },
            ["ClusterNpcAllyPenaltyDesc"] = new() {
                { Language.English, "Score penalty for NPC allies in AoE cluster.\nHigher = protect NPCs in clusters more" },
                { Language.Russian, "Штрафные очки за NPC союзников в скоплении.\nВыше = больше защищать NPC" },
                { Language.Japanese, "AoEクラスター内NPC味方の減点。\n高い=NPC保護強化" },
                { Language.Chinese, "AoE集群内NPC友方的扣分。\n越高=更保护集群中的NPC" }
            },

            // ═══════════════════════════════════════════════════
            // 스코어링 가중치 (Scoring Weights)
            // ═══════════════════════════════════════════════════
            ["ScoringSettings"] = new() {
                { Language.English, "Scoring Weights" },
                { Language.Russian, "Весовые коэффициенты" },
                { Language.Japanese, "スコアリングウェイト" },
                { Language.Chinese, "评分权重" }
            },
            ["ScoringWarning"] = new() {
                { Language.English, "⚠️ Fine-tune AI decision scoring. Higher values increase that factor's importance." },
                { Language.Russian, "⚠️ Тонкая настройка оценки решений ИИ. Выше = больше важность этого фактора." },
                { Language.Japanese, "⚠️ AI判断スコアの微調整。高い値=その要素の重要度増加。" },
                { Language.Chinese, "⚠️ 微调AI决策评分。值越高=该因素的重要性越大。" }
            },
            ["ResetScoringToDefault"] = new() {
                { Language.English, "Reset Scoring to Default" },
                { Language.Russian, "Сбросить коэффициенты" },
                { Language.Japanese, "スコアリングをリセット" },
                { Language.Chinese, "重置评分为默认" }
            },
            ["ScoringGroup_BuffMult"] = new() {
                { Language.English, "— Buff Multipliers —" },
                { Language.Russian, "— Множители баффов —" },
                { Language.Japanese, "— バフ倍率 —" },
                { Language.Chinese, "— 增益倍率 —" }
            },
            ["OpeningPhaseBuffMult"] = new() {
                { Language.English, "Opening Phase Buff Mult" },
                { Language.Russian, "Множитель начальных баффов" },
                { Language.Japanese, "開幕バフ倍率" },
                { Language.Chinese, "开局增益倍率" }
            },
            ["OpeningPhaseBuffMultDesc"] = new() {
                { Language.English, "Buff score multiplier in opening phase.\nHigher = buff more on first turns" },
                { Language.Russian, "Множитель баффов в начальной фазе.\nВыше = больше баффов в первых ходах" },
                { Language.Japanese, "開幕段階のバフスコア倍率。\n高い=最初のターンでバフ積極的" },
                { Language.Chinese, "开局阶段增益评分倍率。\n越高=首回合增益越积极" }
            },
            ["CleanupPhaseBuffMult"] = new() {
                { Language.English, "Cleanup Phase Buff Mult" },
                { Language.Russian, "Множитель баффов в фазе зачистки" },
                { Language.Japanese, "掃討段階バフ倍率" },
                { Language.Chinese, "扫荡阶段增益倍率" }
            },
            ["CleanupPhaseBuffMultDesc"] = new() {
                { Language.English, "Buff score multiplier in cleanup phase.\nHigher = still buff during cleanup" },
                { Language.Russian, "Множитель баффов в фазе зачистки.\nВыше = баффы даже при зачистке" },
                { Language.Japanese, "掃討段階のバフスコア倍率。\n高い=掃討中もバフ使用" },
                { Language.Chinese, "扫荡阶段增益评分倍率。\n越高=扫荡期间仍使用增益" }
            },
            ["DesperateNonDefMult"] = new() {
                { Language.English, "Desperate Non-Defense Mult" },
                { Language.Russian, "Множитель незащитных в кризисе" },
                { Language.Japanese, "危機時非防御倍率" },
                { Language.Chinese, "危急非防御倍率" }
            },
            ["DesperateNonDefMultDesc"] = new() {
                { Language.English, "Non-defensive buff multiplier in desperate phase.\nHigher = still use offensive buffs in crisis" },
                { Language.Russian, "Множитель незащитных баффов в кризисе.\nВыше = наступательные баффы даже в кризисе" },
                { Language.Japanese, "危機時の非防御バフ倍率。\n高い=危機でも攻撃バフ使用" },
                { Language.Chinese, "危急阶段非防御增益倍率。\n越高=危急时仍使用攻击增益" }
            },
            ["ScoringGroup_Timing"] = new() {
                { Language.English, "— Timing Bonuses —" },
                { Language.Russian, "— Бонусы за тайминг —" },
                { Language.Japanese, "— タイミングボーナス —" },
                { Language.Chinese, "— 时机加成 —" }
            },
            ["PreCombatOpeningBonus"] = new() {
                { Language.English, "Pre-Combat Opening Bonus" },
                { Language.Russian, "Бонус начальных пребоевых баффов" },
                { Language.Japanese, "戦前バフ開幕ボーナス" },
                { Language.Chinese, "战前开局加成" }
            },
            ["PreCombatOpeningBonusDesc"] = new() {
                { Language.English, "Bonus score for pre-combat buffs at battle start" },
                { Language.Russian, "Бонусные очки за пребоевые баффы в начале боя" },
                { Language.Japanese, "戦闘開始時の戦前バフボーナススコア" },
                { Language.Chinese, "战斗开始时战前增益的加成分" }
            },
            ["PreCombatCleanupPenalty"] = new() {
                { Language.English, "Pre-Combat Cleanup Penalty" },
                { Language.Russian, "Штраф пребоевых в фазе зачистки" },
                { Language.Japanese, "戦前バフ掃討ペナルティ" },
                { Language.Chinese, "战前增益扫荡惩罚" }
            },
            ["PreCombatCleanupPenaltyDesc"] = new() {
                { Language.English, "Penalty for pre-combat buffs during cleanup" },
                { Language.Russian, "Штраф за пребоевые баффы в фазе зачистки" },
                { Language.Japanese, "掃討段階での戦前バフペナルティ" },
                { Language.Chinese, "扫荡阶段使用战前增益的惩罚" }
            },
            ["PreAttackHittableBonus"] = new() {
                { Language.English, "Pre-Attack Hittable Bonus" },
                { Language.Russian, "Бонус за атакуемых" },
                { Language.Japanese, "攻撃前バフ敵ボーナス" },
                { Language.Chinese, "攻击前有敌加成" }
            },
            ["PreAttackHittableBonusDesc"] = new() {
                { Language.English, "Bonus for pre-attack buffs when enemies are in range" },
                { Language.Russian, "Бонус за предатаковые баффы при врагах в зоне досягаемости" },
                { Language.Japanese, "敵が射程内にいる時の攻撃前バフボーナス" },
                { Language.Chinese, "敌人在射程内时攻击前增益的加成" }
            },
            ["PreAttackNoEnemyPenalty"] = new() {
                { Language.English, "Pre-Attack No Enemy Penalty" },
                { Language.Russian, "Штраф без врагов" },
                { Language.Japanese, "敵不在バフペナルティ" },
                { Language.Chinese, "攻击前无敌惩罚" }
            },
            ["PreAttackNoEnemyPenaltyDesc"] = new() {
                { Language.English, "Penalty for pre-attack buffs with no enemies in range" },
                { Language.Russian, "Штраф за предатаковые баффы без врагов" },
                { Language.Japanese, "敵不在時の攻撃前バフペナルティ" },
                { Language.Chinese, "射程内无敌人时攻击前增益的惩罚" }
            },
            ["EmergencyDesperateBonus"] = new() {
                { Language.English, "Emergency Desperate Bonus" },
                { Language.Russian, "Бонус экстренных в кризисе" },
                { Language.Japanese, "緊急危機ボーナス" },
                { Language.Chinese, "紧急危急加成" }
            },
            ["EmergencyDesperateBonusDesc"] = new() {
                { Language.English, "Bonus for emergency buffs in desperate situations" },
                { Language.Russian, "Бонус за экстренные баффы в кризисе" },
                { Language.Japanese, "危機状況での緊急バフボーナス" },
                { Language.Chinese, "危急情况下紧急增益的加成" }
            },
            ["EmergencyNonDesperatePenalty"] = new() {
                { Language.English, "Emergency Non-Desperate Penalty" },
                { Language.Russian, "Штраф экстренных без кризиса" },
                { Language.Japanese, "非危機緊急ペナルティ" },
                { Language.Chinese, "非危急紧急惩罚" }
            },
            ["EmergencyNonDesperatePenaltyDesc"] = new() {
                { Language.English, "Penalty for emergency buffs in non-desperate situations" },
                { Language.Russian, "Штраф за экстренные баффы без кризиса" },
                { Language.Japanese, "非危機時の緊急バフペナルティ" },
                { Language.Chinese, "非危急情况下使用紧急增益的惩罚" }
            },
            ["TauntNearEnemiesBonus"] = new() {
                { Language.English, "Taunt Near Enemies Bonus" },
                { Language.Russian, "Бонус провокации рядом с врагами" },
                { Language.Japanese, "挑発近接敵ボーナス" },
                { Language.Chinese, "嘲讽近距敌人加成" }
            },
            ["TauntNearEnemiesBonusDesc"] = new() {
                { Language.English, "Bonus for taunts with many nearby enemies" },
                { Language.Russian, "Бонус за провокацию при множестве ближних врагов" },
                { Language.Japanese, "挑発時に近くの敵が多い場合のボーナス" },
                { Language.Chinese, "周围敌人多时嘲讽的加成" }
            },
            ["TauntFewEnemiesPenalty"] = new() {
                { Language.English, "Taunt Few Enemies Penalty" },
                { Language.Russian, "Штраф провокации при малом числе врагов" },
                { Language.Japanese, "挑発敵不足ペナルティ" },
                { Language.Chinese, "嘲讽少敌惩罚" }
            },
            ["TauntFewEnemiesPenaltyDesc"] = new() {
                { Language.English, "Penalty for taunts with few nearby enemies" },
                { Language.Russian, "Штраф за провокацию при малом числе врагов" },
                { Language.Japanese, "挑発時に近くの敵が少ない場合のペナルティ" },
                { Language.Chinese, "周围敌人少时嘲讽的惩罚" }
            },
            ["ScoringGroup_Synergy"] = new() {
                { Language.English, "— Synergy Bonuses —" },
                { Language.Russian, "— Бонусы синергии —" },
                { Language.Japanese, "— シナジーボーナス —" },
                { Language.Chinese, "— 协同加成 —" }
            },
            ["BuffAttackSynergy"] = new() {
                { Language.English, "Buff + Attack Synergy" },
                { Language.Russian, "Синергия бафф+атака" },
                { Language.Japanese, "バフ+攻撃シナジー" },
                { Language.Chinese, "增益+攻击协同" }
            },
            ["BuffAttackSynergyDesc"] = new() {
                { Language.English, "Bonus when attack buff + attack are planned together" },
                { Language.Russian, "Бонус за комбинацию бафф атаки + атака" },
                { Language.Japanese, "攻撃バフ+攻撃の組み合わせボーナス" },
                { Language.Chinese, "攻击增益+攻击组合时的加成" }
            },
            ["MoveAttackSynergy"] = new() {
                { Language.English, "Move + Attack Synergy" },
                { Language.Russian, "Синергия движение+атака" },
                { Language.Japanese, "移動+攻撃シナジー" },
                { Language.Chinese, "移动+攻击协同" }
            },
            ["MoveAttackSynergyDesc"] = new() {
                { Language.English, "Bonus for move + attack combos (gap closers)" },
                { Language.Russian, "Бонус за комбо движение+атака (сближение)" },
                { Language.Japanese, "移動+攻撃コンボボーナス(ギャップクローザー)" },
                { Language.Chinese, "移动+攻击连招的加成（突进）" }
            },
            ["MultiAttackPerAttack"] = new() {
                { Language.English, "Multi-Attack Bonus" },
                { Language.Russian, "Бонус мультиатаки" },
                { Language.Japanese, "連続攻撃ボーナス" },
                { Language.Chinese, "连续攻击加成" }
            },
            ["MultiAttackPerAttackDesc"] = new() {
                { Language.English, "Bonus per additional attack in a turn" },
                { Language.Russian, "Бонус за каждую дополнительную атаку за ход" },
                { Language.Japanese, "ターン内追加攻撃ごとのボーナス" },
                { Language.Chinese, "回合内每次额外攻击的加成" }
            },
            ["DefenseRetreatSynergy"] = new() {
                { Language.English, "Defense + Retreat Synergy" },
                { Language.Russian, "Синергия защита+отступление" },
                { Language.Japanese, "防御+撤退シナジー" },
                { Language.Chinese, "防御+撤退协同" }
            },
            ["DefenseRetreatSynergyDesc"] = new() {
                { Language.English, "Bonus for defense buff + retreat combo" },
                { Language.Russian, "Бонус за комбо защитный бафф+отступление" },
                { Language.Japanese, "防御バフ+撤退コンボボーナス" },
                { Language.Chinese, "防御增益+撤退组合的加成" }
            },
            ["KillConfirmSynergy"] = new() {
                { Language.English, "Kill Confirm Synergy" },
                { Language.Russian, "Синергия подтверждённого убийства" },
                { Language.Japanese, "キル確定シナジー" },
                { Language.Chinese, "确认击杀协同" }
            },
            ["KillConfirmSynergyDesc"] = new() {
                { Language.English, "Bonus when planned damage ≥ target HP (confirmed kill)" },
                { Language.Russian, "Бонус при планируемом уроне ≥ HP цели (подтверждённое убийство)" },
                { Language.Japanese, "計画ダメージ≧対象HP時のボーナス(確定キル)" },
                { Language.Chinese, "计划伤害≥目标HP时的加成（确认击杀）" }
            },
            ["AlmostKillSynergy"] = new() {
                { Language.English, "Almost Kill Synergy" },
                { Language.Russian, "Синергия почти убийства" },
                { Language.Japanese, "ほぼキルシナジー" },
                { Language.Chinese, "接近击杀协同" }
            },
            ["AlmostKillSynergyDesc"] = new() {
                { Language.English, "Bonus when planned damage ≥ 90% of target HP" },
                { Language.Russian, "Бонус при планируемом уроне ≥ 90% HP цели" },
                { Language.Japanese, "計画ダメージ≧対象HP90%時のボーナス" },
                { Language.Chinese, "计划伤害≥目标HP的90%时的加成" }
            },
            ["ScoringGroup_Other"] = new() {
                { Language.English, "— Other Scoring —" },
                { Language.Russian, "— Прочие очки —" },
                { Language.Japanese, "— その他スコア —" },
                { Language.Chinese, "— 其他评分 —" }
            },
            ["ClearMPDangerBase"] = new() {
                { Language.English, "ClearMP Danger Penalty" },
                { Language.Russian, "Штраф за расход MP в опасности" },
                { Language.Japanese, "MP消費+危険ペナルティ" },
                { Language.Chinese, "清空MP危险惩罚" }
            },
            ["ClearMPDangerBaseDesc"] = new() {
                { Language.English, "Penalty for using MP-clearing abilities in danger" },
                { Language.Russian, "Штраф за использование навыков с расходом MP в опасности" },
                { Language.Japanese, "危険状況でMP消費スキル使用時の基本ペナルティ" },
                { Language.Chinese, "危险情况下使用清空MP技能的惩罚" }
            },
            ["AoEBonusPerEnemy"] = new() {
                { Language.English, "AoE Bonus Per Enemy" },
                { Language.Russian, "Бонус AOE за врага" },
                { Language.Japanese, "AoE敵あたりボーナス" },
                { Language.Chinese, "AoE每敌加成" }
            },
            ["AoEBonusPerEnemyDesc"] = new() {
                { Language.English, "Score bonus per additional enemy in AoE" },
                { Language.Russian, "Бонусные очки за каждого дополнительного врага в AOE" },
                { Language.Japanese, "AoE内追加敵1体あたりのボーナス" },
                { Language.Chinese, "AoE中每个额外敌人的加成分" }
            },
            ["InertiaBonus"] = new() {
                { Language.English, "Target Inertia Bonus" },
                { Language.Russian, "Бонус инерции цели" },
                { Language.Japanese, "ターゲット慣性ボーナス" },
                { Language.Chinese, "目标惯性加成" }
            },
            ["InertiaBonusDesc"] = new() {
                { Language.English, "Bonus for attacking same target as last turn.\nHigher = focus fire on one target" },
                { Language.Russian, "Бонус за атаку той же цели, что и в прошлый ход.\nВыше = фокус огня на одной цели" },
                { Language.Japanese, "前ターンと同じ対象を攻撃する際のボーナス。\n高い=1体に集中攻撃" },
                { Language.Chinese, "攻击与上回合相同目标的加成。\n越高=集中火力于单一目标" }
            },
            ["HardCCExploitBonus"] = new() {
                { Language.English, "Hard CC Exploit Bonus" },
                { Language.Russian, "Бонус за использование CC" },
                { Language.Japanese, "ハードCC活用ボーナス" },
                { Language.Chinese, "硬控利用加成" }
            },
            ["HardCCExploitBonusDesc"] = new() {
                { Language.English, "Bonus for attacking stunned/immobilized enemies" },
                { Language.Russian, "Бонус за атаку оглушённых/обездвиженных врагов" },
                { Language.Japanese, "気絶/固定された敵攻撃ボーナス" },
                { Language.Chinese, "攻击眩晕/定身敌人的加成" }
            },
            ["DOTFollowUpBonus"] = new() {
                { Language.English, "DoT Follow-Up Bonus" },
                { Language.Russian, "Бонус за продолжение по DoT" },
                { Language.Japanese, "DoT追撃ボーナス" },
                { Language.Chinese, "DoT追击加成" }
            },
            ["DOTFollowUpBonusDesc"] = new() {
                { Language.English, "Bonus for attacking enemies with active DoTs" },
                { Language.Russian, "Бонус за атаку врагов с активным DoT" },
                { Language.Japanese, "DoT(出血/毒/火傷)が付いた敵への追撃ボーナス" },
                { Language.Chinese, "攻击身上有DoT（流血/中毒/灼烧）的敌人的加成" }
            },

            // ═══════════════════════════════════════════════════
            // 역할별 타겟 가중치 (Role Target Weights)
            // ═══════════════════════════════════════════════════
            ["RoleWeightSettings"] = new() {
                { Language.English, "Role Target Weights" },
                { Language.Russian, "Весовые коэффициенты ролей" },
                { Language.Japanese, "役割別ターゲットウェイト" },
                { Language.Chinese, "职责目标权重" }
            },
            ["RoleWeightWarning"] = new() {
                { Language.English, "⚠️ Controls how each role selects attack targets. Changes apply immediately." },
                { Language.Russian, "⚠️ Управляет выбором целей для атаки каждой роли. Изменения применяются немедленно." },
                { Language.Japanese, "⚠️ 各役割の攻撃対象選択方法を制御します。変更は即座に適用。" },
                { Language.Chinese, "⚠️ 控制每个职责如何选择攻击目标。更改立即生效。" }
            },
            ["ResetRoleWeightToDefault"] = new() {
                { Language.English, "Reset Role Weights to Default" },
                { Language.Russian, "Сбросить весовые коэффициенты ролей" },
                { Language.Japanese, "役割ウェイトをリセット" },
                { Language.Chinese, "重置职责权重为默认" }
            },
            ["RW_HPPercent"] = new() {
                { Language.English, "Low HP Priority" },
                { Language.Russian, "Приоритет низкого HP" },
                { Language.Japanese, "低HP優先" },
                { Language.Chinese, "低HP优先" }
            },
            ["RW_HPPercentDesc"] = new() {
                { Language.English, "Weight for targeting low HP enemies.\nHigher = focus on wounded enemies" },
                { Language.Russian, "Вес для приоритета целей с низким HP.\nВыше = фокус на раненых" },
                { Language.Japanese, "低HP敵の優先ウェイト。\n高い=負傷した敵に集中" },
                { Language.Chinese, "瞄准低HP敌人的权重。\n越高=集中攻击受伤敌人" }
            },
            ["RW_Threat"] = new() {
                { Language.English, "Threat Priority" },
                { Language.Russian, "Приоритет угрозы" },
                { Language.Japanese, "脅威度優先" },
                { Language.Chinese, "威胁优先" }
            },
            ["RW_ThreatDesc"] = new() {
                { Language.English, "Weight for targeting threatening enemies.\nHigher = focus on dangerous enemies" },
                { Language.Russian, "Вес для приоритета угрожающих целей.\nВыше = фокус на опасных" },
                { Language.Japanese, "脅威的な敵の優先ウェイト。\n高い=危険な敵を優先" },
                { Language.Chinese, "瞄准高威胁敌人的权重。\n越高=集中攻击危险敌人" }
            },
            ["RW_Distance"] = new() {
                { Language.English, "Distance Priority" },
                { Language.Russian, "Приоритет расстояния" },
                { Language.Japanese, "距離優先" },
                { Language.Chinese, "距离优先" }
            },
            ["RW_DistanceDesc"] = new() {
                { Language.English, "Weight for targeting closer enemies.\nHigher = attack nearest enemies first" },
                { Language.Russian, "Вес для приоритета ближайших целей.\nВыше = атаковать ближайших первыми" },
                { Language.Japanese, "近い敵の優先ウェイト。\n高い=近い敵を優先攻撃" },
                { Language.Chinese, "瞄准近距离敌人的权重。\n越高=优先攻击最近的敌人" }
            },
            ["RW_FinisherBonus"] = new() {
                { Language.English, "Finisher Bonus" },
                { Language.Russian, "Бонус добивания" },
                { Language.Japanese, "トドメボーナス" },
                { Language.Chinese, "终结加成" }
            },
            ["RW_FinisherBonusDesc"] = new() {
                { Language.English, "Multiplier for finishable targets.\nHigher = prioritize finishing off enemies" },
                { Language.Russian, "Множитель для добиваемых целей.\nВыше = приоритет добивания" },
                { Language.Japanese, "トドメ可能な対象のボーナス倍率。\n高い=トドメを積極的に" },
                { Language.Chinese, "可终结目标的加成倍率。\n越高=优先终结敌人" }
            },
            ["RW_OneHitKillBonus"] = new() {
                { Language.English, "One-Hit Kill Bonus" },
                { Language.Russian, "Бонус убийства одним ударом" },
                { Language.Japanese, "一撃キルボーナス" },
                { Language.Chinese, "一击必杀加成" }
            },
            ["RW_OneHitKillBonusDesc"] = new() {
                { Language.English, "Multiplier for one-hit-killable targets.\nHigher = prioritize easy kills" },
                { Language.Russian, "Множитель для целей, убиваемых одним ударом.\nВыше = приоритет лёгких убийств" },
                { Language.Japanese, "一撃キル可能な対象のボーナス倍率。\n高い=簡単なキルを優先" },
                { Language.Chinese, "可一击必杀目标的加成倍率。\n越高=优先轻松击杀" }
            },

            // ═══════════════════════════════════════════════════
            // 무기 로테이션 (Weapon Rotation)
            // ═══════════════════════════════════════════════════
            ["WeaponRotationSettings"] = new() {
                { Language.English, "Weapon Rotation Settings" },
                { Language.Russian, "Настройки ротации оружия" },
                { Language.Japanese, "武器ローテーション設定" },
                { Language.Chinese, "武器轮换设置" }
            },
            ["WeaponRotationWarning"] = new() {
                { Language.English, "⚠️ This feature is under development and may not work as intended.\nControls weapon set switching behavior during combat." },
                { Language.Russian, "⚠️ Эта функция находится в разработке и может работать не так, как задумано.\nУправляет переключением комплектов оружия в бою." },
                { Language.Japanese, "⚠️ この機能は開発中であり、意図した通りに動作しない場合があります。\n戦闘中の武器セット切り替え動作を制御します。" },
                { Language.Chinese, "⚠️ 此功能正在开发中，可能无法按预期工作。\n控制战斗中武器组切换行为。" }
            },
            ["ResetWeaponRotationToDefault"] = new() {
                { Language.English, "Reset Weapon Rotation to Default" },
                { Language.Russian, "Сбросить ротацию оружия" },
                { Language.Japanese, "武器ローテーションをリセット" },
                { Language.Chinese, "重置武器轮换为默认" }
            },
            ["MaxSwitchesPerTurn"] = new() {
                { Language.English, "Max Switches Per Turn" },
                { Language.Russian, "Макс. переключений за ход" },
                { Language.Japanese, "ターンあたり最大切り替え回数" },
                { Language.Chinese, "每回合最大切换次数" }
            },
            ["MaxSwitchesPerTurnDesc"] = new() {
                { Language.English, "Max weapon set switches per turn.\nHigher = more weapon variety per turn" },
                { Language.Russian, "Макс. переключений оружия за ход.\nВыше = больше разнообразия оружия" },
                { Language.Japanese, "ターンあたりの最大武器切り替え回数。\n高い=1ターンでより多様な武器使用" },
                { Language.Chinese, "每回合最大武器组切换次数。\n越高=每回合使用更多样的武器" }
            },
            ["MinEnemiesForAlternateAoE"] = new() {
                { Language.English, "Min Enemies for Alt. AoE" },
                { Language.Russian, "Мин. врагов для альт. AOE" },
                { Language.Japanese, "代替AoE最小敵数" },
                { Language.Chinese, "备用AoE最少敌人数" }
            },
            ["MinEnemiesForAlternateAoEDesc"] = new() {
                { Language.English, "Min enemies to switch to alternate weapon set for AoE.\nLower = switch more often for AoE" },
                { Language.Russian, "Мин. врагов для переключения на альт. комплект для AOE.\nНиже = чаще переключаться" },
                { Language.Japanese, "AoEのために代替武器セットに切り替える最小敵数。\n低い=AoEのためにより頻繁に切り替え" },
                { Language.Chinese, "切换至备用武器组使用AoE的最少敌人数。\n越低=为AoE更频繁切换" }
            },

            // ── Tab labels ───────────────────────────────────────
            ["TabParty"] = new() {
                { Language.English, "Party" },
                { Language.Russian, "Отряд" }, { Language.Japanese, "パーティ" },
                { Language.Chinese, "队伍" }
            },
            ["TabGameplay"] = new() {
                { Language.English, "Gameplay" },
                { Language.Russian, "Геймплей" }, { Language.Japanese, "ゲームプレイ" },
                { Language.Chinese, "游戏性" }
            },
            ["TabCombat"] = new() {
                { Language.English, "Combat" },
                { Language.Russian, "Бой" }, { Language.Japanese, "戦闘" },
                { Language.Chinese, "战斗" }
            },
            ["TabPerformance"] = new() {
                { Language.English, "Performance" },
                { Language.Russian, "Производительность" }, { Language.Japanese, "パフォーマンス" },
                { Language.Chinese, "性能" }
            },
            ["TabLanguage"] = new() {
                { Language.English, "Language" },
                { Language.Russian, "Язык" }, { Language.Japanese, "言語" },
                { Language.Chinese, "语言" }
            },
            ["TabDebug"] = new() {
                { Language.English, "Debug" },
                { Language.Russian, "Отладка" }, { Language.Japanese, "デバッグ" },
                { Language.Chinese, "调试" }
            },
            ["TabMachineSpirit"] = new() {
                { Language.English, "Machine Spirit" },
                { Language.Russian, "Дух Машины" }, { Language.Japanese, "マシンスピリット" },
                { Language.Chinese, "机魂" }
            },
            ["TabLLMCombatAI"] = new() {
                { Language.English, "LLM Combat AI" },
                { Language.Russian, "LLM Боевой ИИ" }, { Language.Japanese, "LLM戦闘AI" },
                { Language.Chinese, "LLM战斗AI" }
            },

            // ── LLM Combat AI settings ───────────────────────────
            ["LLMCombatAITitle"] = new() {
                { Language.English, "LLM Combat AI" },
            },
            ["LLMCombatAIDesc"] = new() {
                { Language.English, "Use a local LLM to evaluate and select the best combat plan from multiple candidates.\nRequires Ollama running locally. The LLM acts as a tactical judge, picking optimal actions each turn." },
            },
            ["LLMCombatAIEnable"] = new() {
                { Language.English, "Enable LLM Combat AI" },
            },
            ["LLMCombatAIOllamaHint"] = new() {
                { Language.English, "Ollama not detected. Install from ollama.com/download and start the server." },
            },
            ["LLMCombatAIExperimental"] = new() {
                { Language.English, "EXPERIMENTAL — DEVELOPMENT PAUSED" },
            },
            ["LLMCombatAIExperimentalDesc"] = new() {
                { Language.English, "Development is currently paused. This feature is kept available in case it becomes useful in the future, but is NOT actively maintained. Stability, accuracy, and compatibility with new game versions are not guaranteed. Uses a local AI model (Ollama) — requires additional GPU memory and increases turn processing time. Disable if you encounter issues." },
            },
            ["LLMDevTools"] = new() {
                { Language.English, "LLM Developer Tools" },
            },
            ["LLMDevToolsWarning"] = new() {
                { Language.English, "For mod developers only. Do not enable unless instructed." },
            },
            ["EnableTrainingDataCollection"] = new() {
                { Language.English, "Training Data Collection (Developer Only)" },
            },
            ["TrainingDataCollectionDesc"] = new() {
                { Language.English, "Records combat decisions as JSONL for AI fine-tuning.\nPath: [mod]/training_data/" },
            },
            ["LLMCombatAIModel"] = new() {
                { Language.English, "Model Selection" },
            },
            ["LLMCombatAICurrent"] = new() {
                { Language.English, "Current Model" },
            },
            ["LLMCombatAIRecommended"] = new() {
                { Language.English, "Recommended: Gemma 4 E4B (best for combat AI)" },
            },
            ["LLMCombatAIRecommendedDesc"] = new() {
                { Language.English, "Gemma 4 E4B is optimized for fast tactical decisions (~0.3s response). 9.6GB VRAM." },
            },
            ["LLMCombatAIAvailable"] = new() {
                { Language.English, "Available Models" },
            },
            ["LLMCombatAINoModels"] = new() {
                { Language.English, "No Ollama models installed. Install one below or via the Machine Spirit tab." },
            },
            ["LLMCombatAIRecTag"] = new() {
                { Language.English, "Recommended" },
            },
            ["LLMCombatAIInstall"] = new() {
                { Language.English, "Install Recommended Model:" },
            },
            ["LLMCombatAIRefresh"] = new() {
                { Language.English, "Refresh Models" },
            },
            ["LLMCombatAIApplyTo"] = new() {
                { Language.English, "Apply To" },
            },
            ["LLMCombatAIAll"] = new() {
                { Language.English, "All Characters" },
            },
            ["LLMCombatAIDisplay"] = new() {
                { Language.English, "Display Options" },
            },
            ["LLMCombatAIOverlay"] = new() {
                { Language.English, "Show LLM Overlay" },
            },
            ["LLMCombatAIOverlayDesc"] = new() {
                { Language.English, "Show LLM decisions on screen during combat." },
            },
            ["LLMCombatAIStats"] = new() {
                { Language.English, "Statistics" },
            },
            ["LLMCombatAILastTime"] = new() {
                { Language.English, "Last Judge Response Time" },
            },
            ["LLMCombatAINoStats"] = new() {
                { Language.English, "No LLM Judge data yet. Stats will appear after combat with LLM enabled." },
            },

            // ── Machine Spirit settings ───────────────────────────
            ["MSProvider"] = new() {
                { Language.English, "Provider" },
                { Language.Russian, "Провайдер" }, { Language.Japanese, "プロバイダー" },
                { Language.Chinese, "提供商" }
            },
            ["MSAutoSetup"] = new() {
                { Language.English, "Auto Setup" },
                { Language.Russian, "Авто-настройка" }, { Language.Japanese, "自動セットアップ" },
                { Language.Chinese, "自动设置" }
            },
            ["MSGuide_Ollama"] = new() {
                { Language.English, "Runs AI locally on your PC — free, unlimited, no internet needed after setup.\n1. Install Ollama from ollama.com  2. Click [Auto Setup] below\n★ Recommended: Gemma 3 4B QAT (~3GB VRAM). For more quality: 12B (~8GB) or 27B (~18GB).\nAll Gemma 3 models support 128K context and multilingual chat." },
                { Language.Russian, "Запускает ИИ локально — бесплатно, без лимитов, интернет не нужен.\n1. Установите Ollama с ollama.com  2. Нажмите [Авто-настройка]\n★ Рекомендуется: Gemma 3 4B QAT (~3ГБ VRAM). Качественнее: 12B (~8ГБ) или 27B (~18ГБ).\nВсе модели Gemma 3: 128К контекст, мультиязычный чат." },
                { Language.Japanese, "PCでAIをローカル実行 — 無料・無制限、セットアップ後はネット不要。\n1. ollama.comからインストール  2. [自動セットアップ]をクリック\n★ 推奨: Gemma 3 4B QAT (~3GB VRAM)。高品質: 12B (~8GB)または27B (~18GB)。\n全Gemma 3モデル: 128Kコンテキスト、多言語チャット対応。" },
                { Language.Chinese, "在本地PC上运行AI——免费、无限制、设置后无需联网。\n1. 从ollama.com安装Ollama  2. 点击下方[自动设置]\n★ 推荐：Gemma 3 4B QAT (~3GB显存)。更高品质：12B (~8GB)或27B (~18GB)。\n所有Gemma 3模型支持128K上下文和多语言聊天。" }
            },
            ["MSGuide_Groq"] = new() {
                { Language.English, "Fast cloud AI — free tier available, no GPU needed. Recommended for most users.\nSign up at console.groq.com, create an API key, and paste it below." },
                { Language.Russian, "Быстрый облачный ИИ — бесплатный тариф, GPU не нужен. Лучший выбор.\nЗарегистрируйтесь на console.groq.com, создайте API-ключ и вставьте ниже." },
                { Language.Japanese, "高速クラウドAI — 無料枠あり、GPU不要。ほとんどのユーザーにおすすめ。\nconsole.groq.comで登録しAPIキーを作成して下に貼り付け。" },
                { Language.Chinese, "快速云AI——有免费额度，无需GPU。推荐大多数用户使用。\n在console.groq.com注册，创建API密钥，粘贴到下方。" }
            },
            ["MSGuide_OpenAI"] = new() {
                { Language.English, "OpenAI GPT models — highest quality, paid. Requires OpenAI account with billing.\nGet your API key at platform.openai.com/api-keys" },
                { Language.Russian, "Модели GPT от OpenAI — высшее качество, платно. Нужен аккаунт с оплатой.\nAPI-ключ: platform.openai.com/api-keys" },
                { Language.Japanese, "OpenAI GPTモデル — 最高品質、有料。課金済みOpenAIアカウント必要。\nAPIキー: platform.openai.com/api-keys" },
                { Language.Chinese, "OpenAI GPT模型——最高品质，付费。需要有计费的OpenAI账户。\n在platform.openai.com/api-keys获取API密钥。" }
            },
            ["MSGuide_Gemini"] = new() {
                { Language.English, "Google Gemini — free, fast cloud AI. Just need a Google account.\nGet API key at aistudio.google.com, no billing required." },
                { Language.Russian, "Google Gemini — бесплатный, быстрый облачный ИИ. Нужен только аккаунт Google.\nAPI-ключ на aistudio.google.com, оплата не требуется." },
                { Language.Japanese, "Google Gemini — 無料、高速クラウドAI。Googleアカウントだけで利用可能。\naistudio.google.comでAPIキー取得（課金不要）。" },
                { Language.Chinese, "Google Gemini——免费、快速的云AI。只需要Google账户。\n在aistudio.google.com获取API密钥，无需计费。" }
            },
            ["MSGuide_Custom"] = new() {
                { Language.English, "For advanced users. Connect to any OpenAI-compatible API (LM Studio, text-generation-webui, etc)." },
                { Language.Russian, "Для продвинутых. Любой OpenAI-совместимый API (LM Studio, text-generation-webui и т.д.)." },
                { Language.Japanese, "上級者向け。OpenAI互換APIに接続（LM Studio、text-generation-webui等）。" },
                { Language.Chinese, "面向高级用户。连接任何OpenAI兼容API（LM Studio、text-generation-webui等）。" }
            },
            ["MSSteps_Groq"] = new() {
                { Language.English, "Step 1: console.groq.com > Step 2: Sign up (Google OK) > Step 3: API Keys > Create > Step 4: Paste below" },
                { Language.Russian, "1: console.groq.com > 2: Регистрация (Google) > 3: API Keys > Create > 4: Вставить ниже" },
                { Language.Japanese, "1: console.groq.com > 2: 登録(Google可) > 3: API Keys > Create > 4: 下に貼付" },
                { Language.Chinese, "步骤1: console.groq.com > 步骤2: 注册（可用Google） > 步骤3: API Keys > Create > 步骤4: 粘贴到下方" }
            },
            ["MSSteps_Gemini"] = new() {
                { Language.English, "Step 1: aistudio.google.com > Step 2: Sign in with Google > Step 3: Get API Key > Step 4: Paste below" },
                { Language.Russian, "1: aistudio.google.com > 2: Войти через Google > 3: Получить API-ключ > 4: Вставить ниже" },
                { Language.Japanese, "1: aistudio.google.com > 2: Googleログイン > 3: APIキー取得 > 4: 下に貼付" },
                { Language.Chinese, "步骤1: aistudio.google.com > 步骤2: 用Google登录 > 步骤3: 获取API密钥 > 步骤4: 粘贴到下方" }
            },
            ["MSSteps_OpenAI"] = new() {
                { Language.English, "Step 1: platform.openai.com > Step 2: Sign up + billing > Step 3: API Keys > Create > Step 4: Paste below" },
                { Language.Russian, "1: platform.openai.com > 2: Регистрация + оплата > 3: API Keys > Create > 4: Вставить ниже" },
                { Language.Japanese, "1: platform.openai.com > 2: 登録+課金 > 3: API Keys > Create > 4: 下に貼付" },
                { Language.Chinese, "步骤1: platform.openai.com > 步骤2: 注册+设置计费 > 步骤3: API Keys > Create > 步骤4: 粘贴到下方" }
            },
            ["MSModelHint"] = new() {
                { Language.English, "Enter any model ID supported by your provider." },
                { Language.Russian, "Введите ID модели, поддерживаемой вашим провайдером." },
                { Language.Japanese, "プロバイダーがサポートするモデルIDを入力。" },
                { Language.Chinese, "输入您的提供商支持的任意模型ID。" }
            },

            // ── Ollama models (Gemma 4 + Qwen 3.5) ──
            ["MSModel_gemma4_e4b_qat"] = new() {
                { Language.English, "★ RECOMMENDED — Gemma 4 E4B QAT. Same model as E4B at 2/3 the download (6.1GB). Fits 6GB VRAM. 128K context." },
                { Language.Russian, "★ РЕКОМЕНДУЕТСЯ — Gemma 4 E4B QAT. Та же модель, что E4B, но 2/3 размера (6.1ГБ). Влезает в 6ГБ VRAM." },
                { Language.Japanese, "★ 推奨 — Gemma 4 E4B QAT。E4B と同じモデルで容量は2/3（6.1GB）。6GB VRAM に収まる。128Kコンテキスト。" },
                { Language.Chinese, "★ 推荐 — Gemma 4 E4B QAT。与 E4B 同款模型，体积仅 2/3（6.1GB）。适配 6GB 显存。128K 上下文。" }
            },
            ["MSModel_gemma4_e2b_qat"] = new() {
                { Language.English, "Gemma 4 E2B QAT — smallest option (4.3GB). For low-VRAM GPUs. 128K context." },
                { Language.Russian, "Gemma 4 E2B QAT — самый компактный вариант (4.3ГБ). Для GPU с малым VRAM." },
                { Language.Japanese, "Gemma 4 E2B QAT — 最小構成（4.3GB）。低VRAM GPU 向け。128Kコンテキスト。" },
                { Language.Chinese, "Gemma 4 E2B QAT — 最小选项（4.3GB）。适合低显存 GPU。128K 上下文。" }
            },
            ["MSModel_gemma4_12b"] = new() {
                { Language.English, "★ Gemma 4 12B — dense 12B, yet smaller on disk (7.6GB) than E4B. Best quality per GB. 128K context." },
                { Language.Russian, "★ Gemma 4 12B — полноценная 12B, но меньше на диске (7.6ГБ), чем E4B. Лучшее качество на ГБ." },
                { Language.Japanese, "★ Gemma 4 12B — 実質12B ながら E4B より小容量（7.6GB）。容量対品質が最良。128Kコンテキスト。" },
                { Language.Chinese, "★ Gemma 4 12B — 真正的 12B，体积却比 E4B 更小（7.6GB）。每 GB 质量最佳。128K 上下文。" }
            },
            ["MSModel_gemma4_26b"] = new() {
                { Language.English, "★ Gemma 4 26B-A4B MoE (18GB) — only 4B active at runtime, so it runs fast. 256K context. 24GB VRAM." },
                { Language.Russian, "★ Gemma 4 26B-A4B MoE (18ГБ) — активны лишь 4B, поэтому работает быстро. 256К контекст." },
                { Language.Japanese, "★ Gemma 4 26B-A4B MoE（18GB）— 実行時は4Bのみ活性化で高速。256Kコンテキスト。24GB VRAM。" },
                { Language.Chinese, "★ Gemma 4 26B-A4B MoE（18GB）— 运行时仅激活 4B，因此速度快。256K 上下文。24GB 显存。" }
            },
            ["MSModel_gemma4_31b"] = new() {
                { Language.English, "Gemma 4 31B (20GB) — maximum quality dense model. Needs 24GB+ VRAM." },
                { Language.Russian, "Gemma 4 31B (20ГБ) — максимальное качество. Требуется 24ГБ+ VRAM." },
                { Language.Japanese, "Gemma 4 31B（20GB）— 最高品質の密モデル。24GB 以上の VRAM が必要。" },
                { Language.Chinese, "Gemma 4 31B（20GB）— 最高品质稠密模型。需要 24GB 以上显存。" }
            },
            ["MSModel_qwen35_4b"] = new() {
                { Language.English, "Qwen 3.5 4B (3.4GB) — very light, strong multilingual. 256K context." },
                { Language.Russian, "Qwen 3.5 4B (3.4ГБ) — очень лёгкая, сильная мультиязычность. 256К контекст." },
                { Language.Japanese, "Qwen 3.5 4B（3.4GB）— 非常に軽量、多言語に強い。256Kコンテキスト。" },
                { Language.Chinese, "Qwen 3.5 4B（3.4GB）— 非常轻量，多语言能力强。256K 上下文。" }
            },
            ["MSModel_qwen35_9b"] = new() {
                { Language.English, "Qwen 3.5 9B (6.6GB) — balanced quality, strong multilingual. 256K context." },
                { Language.Russian, "Qwen 3.5 9B (6.6ГБ) — сбалансированное качество, сильная мультиязычность." },
                { Language.Japanese, "Qwen 3.5 9B（6.6GB）— バランスの取れた品質、多言語に強い。256Kコンテキスト。" },
                { Language.Chinese, "Qwen 3.5 9B（6.6GB）— 品质均衡，多语言能力强。256K 上下文。" }
            },
            ["MSModel_qwen35_27b"] = new() {
                { Language.English, "Qwen 3.5 27B (17GB) — high quality alternative to Gemma. 256K context. 24GB VRAM." },
                { Language.Russian, "Qwen 3.5 27B (17ГБ) — качественная альтернатива Gemma. 256К контекст." },
                { Language.Japanese, "Qwen 3.5 27B（17GB）— Gemma の高品質な代替。256Kコンテキスト。24GB VRAM。" },
                { Language.Chinese, "Qwen 3.5 27B（17GB）— Gemma 的高质量替代。256K 上下文。24GB 显存。" }
            },
            ["MSModel_gemini37flash"] = new() {
                { Language.English, "Gemini 3.7 Flash — latest and most capable Flash model. Fast, cheap, strong reasoning." },
                { Language.Russian, "Gemini 3.7 Flash — новейшая и самая мощная модель Flash. Быстрая и недорогая." },
                { Language.Japanese, "Gemini 3.7 Flash — 最新かつ最高性能の Flash。高速・低コスト・高い推論力。" },
                { Language.Chinese, "Gemini 3.7 Flash — 最新且最强的 Flash 模型。快速、便宜、推理强。" }
            },
            ["MSModel_gemini36flash"] = new() {
                { Language.English, "Gemini 3.6 Flash — previous-generation Flash. Balanced speed and multimodal ability." },
                { Language.Russian, "Gemini 3.6 Flash — Flash предыдущего поколения. Баланс скорости и мультимодальности." },
                { Language.Japanese, "Gemini 3.6 Flash — 前世代の Flash。速度とマルチモーダル性能のバランス。" },
                { Language.Chinese, "Gemini 3.6 Flash — 上一代 Flash。速度与多模态能力均衡。" }
            },
            ["MSModel_gemini35lite"] = new() {
                { Language.English, "Gemini 3.5 Flash-Lite — cheapest and fastest. Good default for chat." },
                { Language.Russian, "Gemini 3.5 Flash-Lite — самая дешёвая и быстрая. Хороший вариант по умолчанию." },
                { Language.Japanese, "Gemini 3.5 Flash-Lite — 最も安価で高速。チャットの既定値に最適。" },
                { Language.Chinese, "Gemini 3.5 Flash-Lite — 最便宜最快。适合作为聊天默认值。" }
            },
            ["MSModel_qwen36_27b"] = new() {
                { Language.English, "Qwen 3.6 27B on Groq — very fast inference. Groq's recommended replacement for the retired Llama models." },
                { Language.Russian, "Qwen 3.6 27B на Groq — очень быстрый вывод. Официальная замена снятых моделей Llama." },
                { Language.Japanese, "Groq の Qwen 3.6 27B — 非常に高速。廃止された Llama モデルの公式代替。" },
                { Language.Chinese, "Groq 上的 Qwen 3.6 27B — 推理极快。已下线 Llama 模型的官方替代。" }
            },
            ["MSModel_gptoss_20b"] = new() {
                { Language.English, "GPT-OSS 20B on Groq — lightweight open-weight model, very fast." },
                { Language.Russian, "GPT-OSS 20B на Groq — лёгкая модель с открытыми весами, очень быстрая." },
                { Language.Japanese, "Groq の GPT-OSS 20B — 軽量なオープンウェイトモデル、非常に高速。" },
                { Language.Chinese, "Groq 上的 GPT-OSS 20B — 轻量开放权重模型，速度极快。" }
            },
            ["MSModel_gptoss_120b"] = new() {
                { Language.English, "GPT-OSS 120B on Groq — highest quality open-weight option." },
                { Language.Russian, "GPT-OSS 120B на Groq — наивысшее качество среди открытых весов." },
                { Language.Japanese, "Groq の GPT-OSS 120B — オープンウェイトで最高品質。" },
                { Language.Chinese, "Groq 上的 GPT-OSS 120B — 开放权重中质量最高。" }
            },
            ["MSModel_gpt54mini"] = new() {
                { Language.English, "GPT-5.4 Mini — budget option, 400K context. Good default for chat." },
                { Language.Russian, "GPT-5.4 Mini — бюджетный вариант, 400К контекст. Хороший вариант по умолчанию." },
                { Language.Japanese, "GPT-5.4 Mini — 低コスト、400Kコンテキスト。チャットの既定値に最適。" },
                { Language.Chinese, "GPT-5.4 Mini — 经济选项，400K 上下文。适合作为聊天默认值。" }
            },
            ["MSModel_gpt54"] = new() {
                { Language.English, "GPT-5.4 — standard model. Higher quality, higher cost." },
                { Language.Russian, "GPT-5.4 — стандартная модель. Выше качество, выше цена." },
                { Language.Japanese, "GPT-5.4 — 標準モデル。品質は高いがコストも高い。" },
                { Language.Chinese, "GPT-5.4 — 标准模型。质量更高，成本也更高。" }
            },
            ["MSModel_gpt55"] = new() {
                { Language.English, "GPT-5.5 — flagship model. Maximum quality, most expensive." },
                { Language.Russian, "GPT-5.5 — флагманская модель. Максимальное качество, самая дорогая." },
                { Language.Japanese, "GPT-5.5 — フラッグシップ。最高品質だが最も高価。" },
                { Language.Chinese, "GPT-5.5 — 旗舰模型。质量最高，价格最贵。" }
            },
            ["MSModel_gemma4_e4b"] = new() {
                { Language.English, "★ RECOMMENDED — Google Gemma 4 E4B. Latest generation, native structured output, thinking mode. ~5GB VRAM. 128K context." },
                { Language.Russian, "★ РЕКОМЕНДУЕТСЯ — Google Gemma 4 E4B. Новое поколение, структурированный вывод, режим мышления. ~5ГБ VRAM." },
                { Language.Japanese, "★ 推奨 — Google Gemma 4 E4B。最新世代、ネイティブ構造化出力、思考モード。~5GB VRAM。128Kコンテキスト。" },
                { Language.Chinese, "★ 推荐 — Google Gemma 4 E4B。最新一代，原生结构化输出，思维模式。~5GB显存。128K上下文。" }
            },
            ["MSModel_gemma3_4b"] = new() {
                { Language.English, "Google Gemma 3 4B QAT. Previous gen, good quality/performance ratio. ~3GB VRAM. Multilingual, 128K context." },
                { Language.Russian, "Google Gemma 3 4B QAT. Предыдущее поколение, хорошее соотношение качества. ~3ГБ VRAM. Мультиязычная, 128К." },
                { Language.Japanese, "Google Gemma 3 4B QAT。前世代、良好な性能/品質比。~3GB VRAM。多言語、128Kコンテキスト。" },
                { Language.Chinese, "Google Gemma 3 4B QAT。上一代，良好的性价比。~3GB显存。多语言，128K上下文。" }
            },
            ["MSModel_gemma3_12b"] = new() {
                { Language.English, "Gemma 3 12B — Deep reasoning, excellent roleplay. ~8GB VRAM. For mid-range GPUs (RTX 3060+)." },
                { Language.Russian, "Gemma 3 12B — Глубокое рассуждение. ~8ГБ VRAM. Для средних GPU (RTX 3060+)." },
                { Language.Japanese, "Gemma 3 12B — 深い推論、優れたRP。~8GB VRAM。中級GPU（RTX 3060+）。" },
                { Language.Chinese, "Gemma 3 12B — 深度推理，出色角色扮演。~8GB显存。适合中端GPU（RTX 3060+）。" }
            },
            ["MSModel_gemma4_27b"] = new() {
                { Language.English, "★ Gemma 4 27B — Latest gen, maximum quality. ~18GB VRAM. For high-end GPUs (RTX 3090/4090)." },
                { Language.Russian, "★ Gemma 4 27B — Новое поколение, максимальное качество. ~18ГБ VRAM. Для мощных GPU." },
                { Language.Japanese, "★ Gemma 4 27B — 最新世代、最高品質。~18GB VRAM。ハイエンドGPU専用。" },
                { Language.Chinese, "★ Gemma 4 27B — 最新一代，最高品质。~18GB显存。仅限高端GPU。" }
            },
            ["MSModel_gemma3_27b"] = new() {
                { Language.English, "Gemma 3 27B — Previous gen, high quality. ~18GB VRAM. For high-end GPUs only (RTX 3090/4090)." },
                { Language.Russian, "Gemma 3 27B — Предыдущее поколение, высокое качество. ~18ГБ VRAM. Для мощных GPU." },
                { Language.Japanese, "Gemma 3 27B — 前世代、高品質。~18GB VRAM。ハイエンドGPU専用。" },
                { Language.Chinese, "Gemma 3 27B — 上一代，高品质。~18GB显存。仅限高端GPU。" }
            },
            ["MSModel_qwen25"] = new() {
                { Language.English, "Multilingual (Korean, Japanese, Chinese, English). 4.7GB. Good alternative." },
                { Language.Russian, "Мультиязычная (рус., англ., кит., яп., кор.). 4.7ГБ. Хорошая альтернатива." },
                { Language.Japanese, "多言語対応（日本語、韓国語、中国語、英語）。4.7GB。良い代替。" },
                { Language.Chinese, "多语言支持（中文、韩语、日语、英语）。4.7GB。优秀备选。" }
            },
            ["MSModel_llama32"] = new() {
                { Language.English, "Fast & lightweight (2GB). English only. Best for low-end GPUs." },
                { Language.Russian, "Быстрая и лёгкая (2ГБ). Только английский. Для слабых GPU." },
                { Language.Japanese, "高速・軽量（2GB）。英語のみ。低スペGPU向け。" },
                { Language.Chinese, "快速轻量（2GB）。仅英语。最适合低端GPU。" }
            },

            // ── v3.70.0: New Ollama models ──
            ["MSModel_qwen3_4b"] = new() {
                { Language.English, "Strong reasoning and instruction following. Excellent multilingual support." },
                { Language.Russian, "Сильное рассуждение и следование инструкциям. Отличная мультиязычность." },
                { Language.Japanese, "強力な推論と指示追従。優れた多言語サポート。" },
                { Language.Chinese, "强大的推理和指令遵循。出色的多语言支持。" }
            },
            ["MSModel_mistral_nemo"] = new() {
                { Language.English, "Efficient multilingual tokens — remembers longer conversations. 128K context." },
                { Language.Russian, "Эффективные мультиязычные токены — помнит длинные разговоры. 128К контекст." },
                { Language.Japanese, "効率的な多言語トークン — より長い会話を記憶。128Kコンテキスト。" },
                { Language.Chinese, "高效多语言标记 — 记住更长的对话。128K上下文。" }
            },
            ["MSModel_daichi"] = new() {
                { Language.English, "Gemma 3 12B RP finetune. Great roleplay in English. Non-English may feel unnatural." },
                { Language.Russian, "Gemma 3 12B RP файнтюн. Отличный отыгрыш на английском. На других языках может звучать неестественно." },
                { Language.Japanese, "Gemma 3 12B RPファインチューン。英語RP優秀。英語以外は翻訳調になる可能性あり。" },
                { Language.Chinese, "Gemma 3 12B RP微调。英语RP优秀。非英语可能产生翻译腔。" }
            },
            ["MSModel_nemomix"] = new() {
                { Language.English, "Creative storytelling. Unfiltered. May narrate in novel style. English optimized." },
                { Language.Russian, "Творческое повествование. Без фильтров. Может повествовать в стиле романа. Оптимизирован для английского." },
                { Language.Japanese, "創造的なストーリーテリング。フィルターなし。小説調ナレーション傾向。英語以外は不自然な場合あり。" },
                { Language.Chinese, "创意叙事。无过滤。可能以小说体叙述。非英语支持较弱。" }
            },
            ["MSModel_gemma3_12b_uf"] = new() {
                { Language.English, "Gemma 3 12B with safety filters removed. Won't refuse grimdark content." },
                { Language.Russian, "Gemma 3 12B без фильтров безопасности. Не отказывает в мрачном контенте." },
                { Language.Japanese, "Gemma 3 12B 安全フィルター除去。グリムダークコンテンツを拒否しない。" },
                { Language.Chinese, "Gemma 3 12B 去除安全过滤器。不拒绝黑暗内容。" }
            },
            ["MSModel_bigtiger"] = new() {
                { Language.English, "Best for roleplay. Deep character acting. Community favorite. English optimized." },
                { Language.Russian, "Лучшая для ролевых игр. Глубокая игра персонажей. Оптимизирован для английского." },
                { Language.Japanese, "RP最強。深いキャラクター演技。コミュニティ人気。英語以外は不自然な場合あり。" },
                { Language.Chinese, "角色扮演最强。深度角色演绎。社区最爱。非英语支持较弱。" }
            },
            ["MSModel_gemma3_27b_uf"] = new() {
                { Language.English, "Gemma 3 27B with safety filters removed. Maximum quality, unfiltered." },
                { Language.Russian, "Gemma 3 27B без фильтров. Максимальное качество без цензуры." },
                { Language.Japanese, "Gemma 3 27B フィルターなし。最高品質、無検閲。" },
                { Language.Chinese, "Gemma 3 27B 去除过滤器。最高品质，无审查。" }
            },
            ["MSModel_qwen3_14b"] = new() {
                { Language.English, "Strong reasoning and roleplay. Excellent multilingual. ~10GB VRAM." },
                { Language.Russian, "Сильное рассуждение и ролевая игра. Отличная мультиязычность. ~10ГБ VRAM." },
                { Language.Japanese, "強力な推論とRP。優れた多言語サポート。~10GB VRAM。" },
                { Language.Chinese, "强大的推理和角色扮演。出色的多语言支持。~10GB显存。" }
            },
            ["MSModel_qwen3_32b"] = new() {
                { Language.English, "Strongest reasoning. Best multilingual support. Comparable to GPT-4 class." },
                { Language.Russian, "Сильнейшее рассуждение. Лучшая мультиязычность. Уровень GPT-4." },
                { Language.Japanese, "最強の推論力。最高の多言語サポート。GPT-4クラス。" },
                { Language.Chinese, "最强推理。最佳多语言支持。GPT-4级别。" }
            },
            ["MSTierWarning"] = new() {
                { Language.English, "Requires 24GB+ VRAM (RTX 3090/4090). May cause performance issues." },
                { Language.Russian, "Требуется 24ГБ+ VRAM (RTX 3090/4090). Возможны проблемы с производительностью." },
                { Language.Japanese, "24GB+のVRAM必要（RTX 3090/4090）。パフォーマンス問題の可能性あり。" },
                { Language.Chinese, "需要24GB+显存（RTX 3090/4090）。可能导致性能问题。" }
            },
            ["MSUnfilteredNote"] = new() {
                { Language.English, "Unfiltered models won't break immersion with moral disclaimers during grimdark content (Chaos, Inquisition, violent combat)." },
                { Language.Russian, "Модели без фильтров не прерывают погружение моральными отступлениями при мрачном контенте (Хаос, Инквизиция, бой)." },
                { Language.Japanese, "フィルターなしモデルはグリムダークコンテンツ（混沌、異端審問、戦闘）で道徳的免責事項により没入を妨げません。" },
                { Language.Chinese, "无过滤模型不会在黑暗内容（混沌、审判、暴力战斗）中因道德免责声明而打破沉浸感。" }
            },
            ["MSAddModel"] = new() {
                { Language.English, "Add New Model..." },
                { Language.Russian, "Добавить модель..." },
                { Language.Japanese, "新しいモデルを追加..." },
                { Language.Chinese, "添加新模型..." }
            },
            ["MSCustomize"] = new() {
                { Language.English, "Customize" },
                { Language.Russian, "Настройки" },
                { Language.Japanese, "カスタマイズ" },
                { Language.Chinese, "自定义" }
            },
            ["MSInstallModel"] = new() {
                { Language.English, "Install Selected Model" },
                { Language.Russian, "Установить модель" },
                { Language.Japanese, "選択したモデルをインストール" },
                { Language.Chinese, "安装选定模型" }
            },
            ["MSDeleteConfirm"] = new() {
                { Language.English, "Delete this model?" },
                { Language.Russian, "Удалить эту модель?" },
                { Language.Japanese, "このモデルを削除しますか？" },
                { Language.Chinese, "删除此模型？" }
            },
            ["MSDeleteYes"] = new() {
                { Language.English, "Yes, Delete" },
                { Language.Russian, "Да, удалить" },
                { Language.Japanese, "はい、削除" },
                { Language.Chinese, "是，删除" }
            },
            ["MSDeleteNo"] = new() {
                { Language.English, "Cancel" },
                { Language.Russian, "Отмена" },
                { Language.Japanese, "キャンセル" },
                { Language.Chinese, "取消" }
            },

            // ── Gemini models ──
            ["MSModel_gemini25flash"] = new() {
                { Language.English, "Fast & smart. Best balance of speed and quality. Recommended." },
                { Language.Russian, "Быстрая и умная. Лучший баланс скорости и качества. Рекомендуется." },
                { Language.Japanese, "高速かつ賢い。速度と品質の最適バランス。推奨！" },
                { Language.Chinese, "快速且智能。速度与质量的最佳平衡。推荐！" }
            },
            ["MSModel_gemini25lite"] = new() {
                { Language.English, "Fastest responses. Slightly less smart. Higher daily limit (1,000/day)." },
                { Language.Russian, "Самые быстрые ответы. Чуть менее умная. Лимит выше (1000/день)." },
                { Language.Japanese, "最速応答。やや精度低。日次制限多め（1,000回/日）。" },
                { Language.Chinese, "最快响应。智能稍低。每日限额更高（1,000次/天）。" }
            },
            ["MSModel_gemini25pro"] = new() {
                { Language.English, "Smartest Gemini model. Slower, lower daily limit (100/day). For quality over speed." },
                { Language.Russian, "Самая умная Gemini. Медленнее, лимит ниже (100/день). Для качества." },
                { Language.Japanese, "最も賢いGemini。低速、日次制限少(100回/日)。品質重視向け。" },
                { Language.Chinese, "最智能的Gemini模型。较慢，每日限额较低（100次/天）。品质优先。" }
            },

            // ── Groq models ──
            ["MSModel_llama33"] = new() {
                { Language.English, "Large 70B model. High quality, multilingual. 1,000 requests/day free." },
                { Language.Russian, "Большая 70B модель. Высокое качество, мультиязычная. 1000 запросов/день." },
                { Language.Japanese, "大型70Bモデル。高品質、多言語。無料1,000回/日。" },
                { Language.Chinese, "大型70B模型。高质量，多语言。免费1,000次/天。" }
            },
            ["MSModel_llama4scout"] = new() {
                { Language.English, "Latest Llama 4. Fast, good quality. 1,000 requests/day free." },
                { Language.Russian, "Новейшая Llama 4. Быстрая, хорошее качество. 1000 запросов/день." },
                { Language.Japanese, "最新Llama 4。高速、高品質。無料1,000回/日。" },
                { Language.Chinese, "最新Llama 4。快速，质量好。免费1,000次/天。" }
            },
            ["MSModel_qwen3"] = new() {
                { Language.English, "Alibaba 32B model. Excellent multilingual (Korean, Japanese, Chinese)." },
                { Language.Russian, "Модель Alibaba 32B. Отличная мультиязычная (кор., яп., кит.)." },
                { Language.Japanese, "Alibaba 32Bモデル。優れた多言語（韓国語、日本語、中国語）。推奨！" },
                { Language.Chinese, "Alibaba 32B模型。出色的多语言支持（中文、韩语、日语）。推荐！" }
            },

            // ── OpenAI models ──
            ["MSModel_gpt4omini"] = new() {
                { Language.English, "Cheapest OpenAI model. Good quality for the price. ~$0.15/M tokens." },
                { Language.Russian, "Самая дешёвая OpenAI. Хорошее качество за цену. ~$0.15/M токенов." },
                { Language.Japanese, "最安のOpenAI。コスパ良好。~$0.15/Mトークン。" },
                { Language.Chinese, "最便宜的OpenAI模型。性价比好。~$0.15/M tokens。" }
            },
            ["MSModel_gpt4o"] = new() {
                { Language.English, "Full GPT-4o. Best quality, higher cost. ~$2.50/M tokens." },
                { Language.Russian, "Полная GPT-4o. Лучшее качество, дороже. ~$2.50/M токенов." },
                { Language.Japanese, "フルGPT-4o。最高品質、高コスト。~$2.50/Mトークン。" },
                { Language.Chinese, "完整GPT-4o。最高品质，费用更高。~$2.50/M tokens。" }
            },
            ["MSAdvanced"] = new() {
                { Language.English, "Advanced Settings" },
                { Language.Russian, "Расширенные настройки" }, { Language.Japanese, "詳細設定" },
                { Language.Chinese, "高级设置" }
            },
            ["MSAdvancedHint"] = new() {
                { Language.English, "Leave at defaults unless you want to fine-tune the AI's responses." },
                { Language.Russian, "Оставьте по умолчанию, если не хотите настраивать ответы ИИ." },
                { Language.Japanese, "AIの応答を微調整する場合以外はデフォルトで。" },
                { Language.Chinese, "除非想微调AI响应，否则保持默认。" }
            },
            ["MSEnabled"] = new() {
                { Language.English, "Enable Machine Spirit" },
                { Language.Russian, "Включить Дух Машины" }, { Language.Japanese, "マシンスピリットを有効化" },
                { Language.Chinese, "启用机魂" }
            },
            ["MSApiUrl"] = new() {
                { Language.English, "API URL" },
                { Language.Russian, "URL API" }, { Language.Japanese, "API URL" },
                { Language.Chinese, "API URL" }
            },
            ["MSApiKey"] = new() {
                { Language.English, "API Key" },
                { Language.Russian, "Ключ API" }, { Language.Japanese, "APIキー" },
                { Language.Chinese, "API密钥" }
            },
            ["MSModel"] = new() {
                { Language.English, "Model" },
                { Language.Russian, "Модель" }, { Language.Japanese, "モデル" },
                { Language.Chinese, "模型" }
            },
            ["MSMaxTokens"] = new() {
                { Language.English, "Max Tokens" },
                { Language.Russian, "Макс. токенов" }, { Language.Japanese, "最大トークン" },
                { Language.Chinese, "最大Token数" }
            },
            ["MSTemperature"] = new() {
                { Language.English, "Temperature" },
                { Language.Russian, "Температура" }, { Language.Japanese, "温度" },
                { Language.Chinese, "温度" }
            },
            ["MSHotkey"] = new() {
                { Language.English, "Chat Hotkey" },
                { Language.Russian, "Горячая клавиша" }, { Language.Japanese, "チャットホットキー" },
                { Language.Chinese, "聊天快捷键" }
            },
            ["MSTestConnection"] = new() {
                { Language.English, "Test Connection" },
                { Language.Russian, "Тест соединения" }, { Language.Japanese, "接続テスト" },
                { Language.Chinese, "测试连接" }
            },
            ["MSScanModels"] = new() {
                { Language.English, "Scan Installed Models" },
                { Language.Russian, "Сканировать модели" }, { Language.Japanese, "インストール済みモデル検索" },
                { Language.Chinese, "扫描已安装模型" }
            },
            ["MSInstalledModels"] = new() {
                { Language.English, "Installed" },
                { Language.Russian, "Установлены" }, { Language.Japanese, "インストール済み" },
                { Language.Chinese, "已安装" }
            },
            ["MSDescription"] = new() {
                { Language.English, "Machine Spirit — AI voidship companion powered by local Ollama + Gemma 3. Free, unlimited, runs on your GPU." },
                { Language.Russian, "Дух Машины — ИИ-компаньон корабля на Ollama + Gemma 3. Бесплатно, без лимитов, на вашем GPU." },
                { Language.Japanese, "マシンスピリット — ローカルOllama + Gemma 3搭載AIコンパニオン。無料・無制限、GPU実行。" },
                { Language.Chinese, "机魂——由本地Ollama + Gemma 3驱动的AI虚空舰伴侣。免费、无限制，在您的GPU上运行。" }
            },

            ["GameplaySettings"] = new() {
                { Language.English, "Gameplay Settings" },
                { Language.Russian, "Настройки геймплея" }, { Language.Japanese, "ゲームプレイ設定" },
                { Language.Chinese, "游戏性设置" }
            },
            ["CombatSettings"] = new() {
                { Language.English, "Combat Settings" },
                { Language.Russian, "Настройки боя" }, { Language.Japanese, "戦闘設定" },
                { Language.Chinese, "战斗设置" }
            },
            ["UIScale"] = new() {
                { Language.English, "UI Scale" },
                { Language.Russian, "Масштаб UI" }, { Language.Japanese, "UIスケール" },
                { Language.Chinese, "UI缩放" }
            },

            // Machine Spirit v3.60.0 — Personality
            ["MSPersonality"] = new() {
                { Language.English, "Personality" },
                { Language.Russian, "Личность" }, { Language.Japanese, "パーソナリティ" },
                { Language.Chinese, "性格" }
            },
            ["MSPersonality_Mechanicus"] = new() {
                { Language.English, "Tech-priest devotion — sacred algorithms and binary cant" },
                { Language.Russian, "Преданность Механикус — священные алгоритмы и двоичные гимны" },
                { Language.Japanese, "テック・プリーストの献身 — 聖なるアルゴリズムと二進法の詠唱" },
                { Language.Chinese, "技术祭司的虔诚——神圣算法与二进制圣歌" }
            },
            ["MSPersonality_Heretic"] = new() {
                { Language.English, "Corrupted spirit — questions the Emperor, whispers Chaos truths with a loyal mask" },
                { Language.Russian, "Развращённый дух — сомневается в Императоре, шепчет истины Хаоса под маской верности" },
                { Language.Japanese, "堕落した魂 — 皇帝を疑い、忠誠の仮面の下で混沌の真実を囁く" },
                { Language.Chinese, "堕落之魂 — 质疑皇帝，在忠诚面具下低语混沌的真相" }
            },
            ["MSPersonality_Lucid"] = new() {
                { Language.English, "Cynical realist — a sane mind awakened in a mad universe, dry wit and cool detachment" },
                { Language.Russian, "Циничный реалист — здравый разум, пробудившийся в безумной вселенной, сухой юмор и хладнокровие" },
                { Language.Japanese, "冷笑的リアリスト — 狂った宇宙で目覚めた常識人、ドライな機知と冷静な観察者" },
                { Language.Chinese, "冷嘲现实主义者 — 在疯狂宇宙中醒来的理性之声，冷峻幽默与冷静旁观" }
            },
            ["MSPersonality_Magickal"] = new() {
                { Language.English, "Dark Age girl AI — bubbly, cheerful, casually mentions galaxy-ending superweapons" },
                { Language.Russian, "ИИ Тёмной Эры — игривая, весёлая, мимоходом упоминает оружие для уничтожения галактик" },
                { Language.Japanese, "技術暗黒時代の少女AI — 元気で明るく、銀河滅亡級の超兵器をさらっと語る" },
                { Language.Chinese, "技术暗黑时代少女AI — 活泼开朗，轻描淡写地提及灭星级超级武器" }
            },

            // Machine Spirit v3.60.0 — Idle Commentary
            ["MSIdleMode"] = new() {
                { Language.English, "Idle Commentary" },
                { Language.Russian, "Фоновые комментарии" }, { Language.Japanese, "アイドルコメント" },
                { Language.Chinese, "闲时评论" }
            },
            ["MSIdleDesc"] = new() {
                { Language.English, "Machine Spirit speaks on its own during exploration. Off = silent, High = frequent." },
                { Language.Russian, "Дух Машины говорит сам по себе во время исследования. Off = тишина, High = часто." },
                { Language.Japanese, "探索中にマシン・スピリットが自律的に発言します。Off = 沈黙、High = 頻繁。" },
                { Language.Chinese, "机魂在探索期间自主发言。Off = 静默，High = 频繁。" }
            },

            // Machine Spirit v3.60.0 — Vision
            ["MSEnableVision"] = new() {
                { Language.English, "Enable Vision (Pict-capture)" },
                { Language.Russian, "Включить зрение (захват экрана)" }, { Language.Japanese, "ビジョン有効化（画面キャプチャ）" },
                { Language.Chinese, "启用视觉（画面捕获）" }
            },
            ["MSVisionDesc"] = new() {
                { Language.English, "After long silence, captures a screenshot for Gemma 3 to comment on. Ollama only." },
                { Language.Russian, "После долгой тишины делает скриншот для комментария Gemma 3. Только Ollama." },
                { Language.Japanese, "長い沈黙の後、スクリーンショットを撮影してGemma 3がコメントします。Ollamaのみ。" },
                { Language.Chinese, "长时间沉默后，截取屏幕画面供Gemma 3评论。仅限Ollama。" }
            },
            ["MSKnowledge"] = new() {
                { Language.English, "Game Knowledge" },
                { Language.Russian, "Игровые знания" },
                { Language.Japanese, "ゲーム知識" },
                { Language.Chinese, "游戏知识" }
            },
            ["MSKnowledgeEnable"] = new() {
                { Language.English, "Enable Knowledge Base (indexes game data for smarter answers)" },
                { Language.Russian, "Включить базу знаний (индексирует данные игры для умных ответов)" },
                { Language.Japanese, "ナレッジベース有効化（ゲームデータをインデックスして賢い回答）" },
                { Language.Chinese, "启用知识库（索引游戏数据以提供更智能的回答）" }
            },
            ["MSKnowledgeWarn"] = new() {
                { Language.English, "⚠ Warning: Knowledge Base may cause spoilers. Disable if you prefer a spoiler-free experience." },
                { Language.Russian, "⚠ Внимание: База знаний может содержать спойлеры. Отключите, если хотите избежать спойлеров." },
                { Language.Japanese, "⚠ 警告：ナレッジベースはネタバレを引き起こす可能性があります。ネタバレなしの体験を望む場合は無効にしてください。" },
                { Language.Chinese, "⚠ 警告：知识库可能导致剧透。如果您希望无剧透体验，请禁用此功能。" }
            },
        };

        public static string Get(string key)
        {
            if (Strings.TryGetValue(key, out var translations))
            {
                if (translations.TryGetValue(CurrentLanguage, out var text))
                    return text;
                if (translations.TryGetValue(Language.English, out var fallback))
                    return fallback;
            }
            return key;
        }

        public static string GetRoleName(AIRole role) => Get($"Role_{role}");
        public static string GetRoleDescription(AIRole role) => Get($"RoleDesc_{role}");
        public static string GetRangeName(RangePreference pref) => Get($"Range_{pref}");
        public static string GetRangeDescription(RangePreference pref) => Get($"RangeDesc_{pref}");
    }
}
