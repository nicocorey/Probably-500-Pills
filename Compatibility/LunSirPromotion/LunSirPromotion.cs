// 伦Sir的升迁之路 LunSir Promotion —— 《深空当铺：可能是偷的》剧情 mod
//
// 接在原作伦警官剧情（第 24 天盘查）之后：借钱打点 → 两次送礼 → 升职判定。
//   成功：卖麻醉品不记“贩毒”证据、盘查查不出（赃物照算），每周三索要梦尘/芬太片；
//         连续 3 周交不够撤回保护；成功路线里举报他：治安部声望 -150 并立刻被盘查。
//   失败：不还钱，每周三来盗卖治安部物资（前四周五折，之后六七折）。
//   塞尔皮科线交汇（v0.4.0，只在升职成功路线）：伦Sir本人悬赏塞尔皮科、举报双倍赏金、证据去向决定伦Sir下场，
//         卖给黑市时要玩家买回证据。
//   救赎线（v0.5.0）：药瘾 ≤ 0 时进入。当线人攒办案记录（满 3 分），保护塞尔皮科；证据交治安部 → 伦Sir作证，
//         升职时听玩家建议：A 接布歇的位子（每两周销案 + 「值得信赖」）／B 进反腐专案组（每周罚没物资五折 + 「可靠供应商」），
//         两者都保命一次（拦下被捕），用掉后销案／罚没物资停止。
//         证据交革命军（v0.5.1）：问玩家意见——留在治安部（+20 治安部声望，结束）／当革命军内线（+30 革命军声望、
//         提前得知治安部行动；内务调查员共来 2 次：先盘查再问话，掩护 −5 治安部声望，两次后结案；供出他则线结束）。
// 设计与台词见项目文档 10、11。天数相对原作伦警官线起始日 L（默认第 11 天）计算。
// 进度存在官方 ModData（每个存档一份）。写法保持 C# 5，用 Windows 自带 csc.exe 编译。
using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace LunSirPromotion
{
    public class LunSirMod : IMod
    {
        public const string ModId = "lunsir-promotion";
        static bool subscribed;
        static ModLog log;

        public void Init(ModManifest manifest)
        {
            log = manifest == null ? null : new ModLog(manifest);
        }

        public void OnEnable() { Subscribe(); }
        public void OnDisable()
        {
            if (!subscribed) return;
            try { ModHook.OnGenerateCustomerVeryLate -= Story.OnGenerate; } catch { }
            subscribed = false;
        }
        static void Subscribe()
        {
            if (subscribed) return;
            ModHook.OnGenerateCustomerVeryLate += Story.OnGenerate;
            subscribed = true;
        }

        public static void Log(string msg)
        {
            if (log != null) log.Log(msg);
            else Debug.Log("[LunSir] " + msg);
        }

        public static void LogError(string msg)
        {
            if (log != null) log.Error(msg);
            else Debug.LogError("[LunSir] " + msg);
        }
    }

    // ---------------- 存档数据 ----------------
    static class Data
    {
        const string M = LunSirMod.ModId;
        public static bool Ready { get { return PlayerStore.Instance != null; } }
        public static int I(string k, int d) { return ModHelper.GetModDataInt(M, k, d); }
        public static void I(string k, int v, bool set) { ModHelper.SetModDataInt(M, k, v); }
        public static bool B(string k) { return ModHelper.GetModDataBool(M, k, false); }
        public static void B(string k, bool v) { ModHelper.SetModDataBool(M, k, v); }
        public static string S(string k) { return ModHelper.GetModData(M, k, ""); }
        public static void S(string k, string v) { ModHelper.SetModData(M, k, v); }

        // stage: "" 未开始 | intro 第 30 天已来 | wait 等约定日 | paid 已交钱 | cig 香烟已交
        //        | lux 奢侈品已交、结果已定 | win 成功 | lose 失败 | end 结束
        public static string Stage { get { return S("stage"); } set { S("stage", value); } }
        public static bool Protect { get { return Ready && B("protect"); } }
    }

    // ---------------- 文本 ----------------
    static class Tx
    {
        public static string T(string key, params object[] args)
        {
            return ModHelper.GetLocalized(LunSirMod.ModId, key, (args != null && args.Length > 0) ? args : null);
        }
    }

    static class Story
    {
        // 来访者 identifier
        const string V30 = "lunpVisit30", VLOAN = "lunpLoan", VRET = "lunpReturn", VCIG = "lunpCig",
                     VLUX = "lunpLux", VRES = "lunpResult", VDEM = "lunpDemand", VSALE = "lunpSale",
                     VSP = "lunpSerpico", VBR = "lunpBroker";

        static int Today { get { return StoreStation.Instance.dayCounter; } }
        static int L { get { return StorylineSchedule.StartDay("lun"); } }   // 原作伦警官线起始日，默认 11

        static int Deadline { get { return L + 25; } }   // 默认第 36 天
        static bool IsWednesday(int day) { return day % 7 == 3; }

        // 难度档：0 漫天要价 1 加价销售 2 微薄利润 3 赤字连连（自定义难度按其档位）
        static int Tier()
        {
            try
            {
                if (ModHelper.IsDifficultyAtLeast("challenge")) return 3;
                if (ModHelper.IsDifficultyAtLeast("hard")) return 2;
                if (ModHelper.IsDifficultyAtLeast("normal")) return 1;
            }
            catch { }
            return 0;
        }
        static int LoanAmount() { return 1000 + 500 * Tier(); }

        // ---------------- 每天生成顾客（排在当天最后） ----------------
        public static void OnGenerate(StoreClientManager mgr)
        {
            try
            {
                if (!Data.Ready || PlayerStore.Instance.endlessMode) return;
                Resolve();
                SerpicoDaily();
                bountyToday = TakeOverSerpicoOfficer(mgr);
                StoreClient c = PickVisit();
                if (c != null && !Queued(mgr, c.identifier))
                {
                    // 升职成功后的每周索要排在当天第一位，其余来访排在最后一位
                    if (c.identifier == VDEM) mgr.AddNextClient(c); else mgr.AddClient(c);
                    LunSirMod.Log("day " + Today + " stage '" + Data.Stage + "' -> " + c.identifier + (c.identifier == VDEM ? " (first)" : " (last)"));
                }
                // 悬赏日不是周三（原作起始日被锚定到别的日子时）：伦警官单独来一趟，替原作的警官
                if (bountyToday != 0 && (c == null || c.identifier != VDEM) && !Queued(mgr, VSP))
                {
                    mgr.AddClient(BountyVisit(bountyToday));
                    LunSirMod.Log("day " + Today + " serpico bounty visit (" + bountyToday + ")");
                }
                bountyToday = 0;
                RProbeQueue(mgr, false);
                StoreClient rs = RSaveVisit();
                if (rs != null && !Queued(mgr, rs.identifier)) { mgr.AddNextClient(rs); LunSirMod.Log("day " + Today + " -> " + rs.identifier + " (first)"); }
                StoreClient br = PickBroker();
                if (br != null && !Queued(mgr, VBR)) { mgr.AddClient(br); LunSirMod.Log("day " + Today + " -> " + VBR); }
            }
            catch (Exception e) { LunSirMod.LogError("OnGenerate failed: " + e); }
        }

        static void DropQueuedInspectors(StoreClientManager mgr)
        {
            try
            {
                List<StoreClient> stack = mgr.GetClientStack();
                if (stack != null) stack.RemoveAll(delegate (StoreClient x) { return x != null && x.identifier == "securityInspector"; });
            }
            catch { }
        }

        static bool Queued(StoreClientManager mgr, string id)
        {
            List<StoreClient> stack = mgr.GetClientStack();
            if (stack == null) return false;
            foreach (StoreClient x in stack) if (x != null && x.identifier == id) return true;
            return false;
        }

        static bool LunAvailable()
        {
            StoreClientData d = PlayerStore.Instance.storeClientData;
            if (d.officerLunArrested) return false;
            return d.lunAddictionLevel > 0;
        }

        // 补结算：来访没正常结束（读档、跳过）时，按已记录的数据推进
        static void Resolve()
        {
            string st = Data.Stage; int day = Today;
            if (st == "wait" && day > Data.I("ret_day", 0))
            {
                if (day <= Deadline) Data.I("ret_day", day, true); else Data.Stage = "end";
            }
            int D = Data.I("pay_day", 0);
            if (st == "paid" && day > D + 3) { FinishCig(); st = Data.Stage; }
            if ((st == "paid" || st == "cig") && day > D + 5) { FinishLux(); st = Data.Stage; }
            if (st == "lux" && day > D + 7) ApplyResult();
            if (Data.I("dem_open", 0) > 0 && day > Data.I("dem_open", 0)) FinishDemand(new List<string>());
            int bm = Data.I("bm_stage", 0);
            if (Data.Stage == "win" && (bm == 1 || bm == 2) && day > Data.I("bm_deadline", 0)) BmFail(true);
            if (Data.Stage == "r_intro" && day > L + 20) Data.Stage = "end";
            if (Data.Stage == "r_task" && day > L + 27) RApplyResult();
        }

        static StoreClient PickVisit()
        {
            string st = Data.Stage; int day = Today; int D = Data.I("pay_day", 0);
            if (st == "" && RedeemAvailable())
            {
                if (day == L + 19) return RVisit30();
                if (day > L + 19) Data.Stage = "end";
                return null;
            }
            if (st.StartsWith("r") && st != "") return RPick();
            if (st == "" || st == "intro")
            {
                if (!LunAvailable()) return null;
                if (st == "" && day == L + 19) return Visit30();
                if (day == L + 20) return LoanVisit(false);
                if (day > L + 20) { Data.Stage = "end"; }
                return null;
            }
            if (st == "wait") return day == Data.I("ret_day", 0) ? LoanVisit(true) : null;
            if (st == "paid" && day == D + 3) return CigVisit();
            if ((st == "paid" || st == "cig") && day == D + 5) return LuxVisit();
            if (st == "lux" && day == D + 7) return ResultVisit();
            if (st == "win" && Data.Protect && day > D + 7 && IsWednesday(day)) return DemandVisit();
            if (st == "lose" && day > D + 7 && IsWednesday(day)) return SaleVisit();
            return null;
        }

        // ---------------- 公共构造 ----------------
        static StoreClient NewLun(string id, int intent)
        {
            StoreClient c = new StoreClient();
            c.identifier = id;
            c.displayName = LocHelper.GetLocalizedClientName("name_lun");
            c.spriteName = "officer_lun";
            c.bubbleColor = "sec";
            StoreClientFactionSetup.InitSecurity(c);
            c.clientIntent = (StoreClient.ClientIntent)intent;   // 1 BUY, 2 SELL, 5 DIALOGUE
            c.arrestable = false;
            c.nonShootable = true;
            c.isNoContributeToEvidence = true;
            return c;
        }

        // 依次写入台词，返回最后一句
        static Dialogue Chain(Dialogue d, string speaker, params string[] lines)
        {
            for (int i = 0; i < lines.Length; i++)
            {
                d.SetText(speaker, lines[i]);
                if (i < lines.Length - 1) d = d.NextDialogue();
            }
            return d;
        }
        static Dialogue NewChain(string speaker, params string[] lines) { return Chain(new Dialogue(), speaker, lines); }

        static StoreClient Done(StoreClient c) { c.CompleteClientCreation(false); return c; }

        static Dialogue Player(string text) { return new Dialogue().SetText("PLAYER", text); }

        // 不能打发走的来访者：最后一句说完后自己离开（原作放贷人、房东同款：CurrentClientLeave(1f)）
        static Dialogue LeaveAfter(Dialogue last, Action extra)
        {
            last.SetEndAction(delegate
            {
                if (extra != null) { try { extra(); } catch (Exception e) { LunSirMod.LogError("end action failed: " + e); } }
                try { DialogUIManager.Instance.CurrentClientLeave(1f); } catch { }
            });
            return last;
        }

        static void AddChoice(Dialogue at, Dialogue choice, Action act, Func<bool> enabled)
        {
            at.AddChoice(DirectoryMaster.Item("$", true), "no choice", "", choice, act, enabled);
        }

        static void Say(StoreClient c, string text)
        {
            try
            {
                Dialogue d = new Dialogue();
                d.SetText(c.displayName, text);
                d.priority = 4;
                DialogUIManager.Instance.StartDialogue(d, false);
            }
            catch { }
        }

        static string[] K(params string[] keys)
        {
            string[] r = new string[keys.Length];
            for (int i = 0; i < keys.Length; i++) r[i] = Tx.T(keys[i]);
            return r;
        }

        // ---------------- ① 第 30 天 ----------------
        static StoreClient Visit30()
        {
            StoreClient c = NewLun(V30, 5);
            Dialogue last = Chain(c.mainDialogue, c.displayName,
                K("lunp_d30_1", "lunp_d30_2", "lunp_d30_3", "lunp_d30_4", "lunp_d30_5", "lunp_d30_6", "lunp_d30_7",
                  "lunp_d30_8", "lunp_d30_9", "lunp_d30_10"));
            last.SetEndAction(delegate { if (Data.Stage == "") Data.Stage = "intro"; });
            c.CompleteClientCreation(false);
            return c;
        }

        // ---------------- ②③ 借钱 / 约定日 ----------------
        static StoreClient LoanVisit(bool isReturn)
        {
            int amount = LoanAmount();
            Data.I("amount", amount, true);
            int day = Today; int dl = Deadline;
            StoreClient c = NewLun(isReturn ? VRET : VLOAN, 5);
            string n = c.displayName;
            Dialogue last;
            if (!isReturn)
                last = Chain(c.mainDialogue, n, Tx.T("lunp_loan_1"), Tx.T("lunp_loan_2"), Tx.T("lunp_loan_3"),
                             Tx.T("lunp_loan_4", amount), Tx.T("lunp_loan_5"));
            else
                last = Chain(c.mainDialogue, n, day >= dl ? Tx.T("lunp_ret_last") : Tx.T("lunp_ret_1"), Tx.T("lunp_ret_2"));

            // 借给他 / 把钱给他
            Dialogue lend = Player(isReturn ? Tx.T("lunp_choice_pay") : Tx.T("lunp_choice_lend", amount));
            Chain(lend.NextDialogue(), n, Tx.T("lunp_lend_1"), Tx.T("lunp_lend_2"));
            AddChoice(last, lend, delegate { Pay(amount); },
                delegate { return PlayerStore.Instance.GetCash() >= amount; });

            // 过几天再来拿 / 再给我几天（最晚 Deadline）
            int maxDays = Math.Min(5, dl - day);
            if (maxDays >= 1)
            {
                Dialogue later = Player(isReturn ? Tx.T("lunp_choice_delay") : Tx.T("lunp_choice_later"));
                Dialogue ask = isReturn
                    ? Chain(later.NextDialogue(), n, Tx.T("lunp_delay_1"), Tx.T("lunp_delay_2", dl))
                    : Chain(later.NextDialogue(), n, Tx.T("lunp_later_1"));
                for (int k = 1; k <= maxDays; k++)
                {
                    int kk = k;
                    Dialogue pick = Player(kk == 1 ? Tx.T("lunp_day_1") : Tx.T("lunp_day_n", kk));
                    pick.NextDialogue().SetText(n, kk == 1 ? Tx.T("lunp_later_tomorrow") : Tx.T("lunp_later_2", kk));
                    AddChoice(ask, pick, delegate
                    {
                        Data.I("ret_day", Today + kk, true);
                        Data.Stage = "wait";
                    }, null);
                }
                AddChoice(last, later, delegate { }, null);
            }

            // 拒绝 → 剧情结束
            Dialogue no = Player(Tx.T("lunp_choice_refuse"));
            Chain(no.NextDialogue(), n, Tx.T("lunp_refuse_1"), Tx.T("lunp_refuse_2"));
            AddChoice(last, no, delegate { Data.Stage = "end"; }, null);

            c.CompleteClientCreation(false);
            return c;
        }

        static void Pay(int amount)
        {
            PlayerStore.Instance.ModCash(-amount, true);
            Data.I("pay_day", Today, true);
            foreach (string k in new string[] { "cig_g", "cig_f", "pts_cig", "lux_mask", "lux_food" }) Data.I(k, 0, true);
            Data.Stage = "paid";
            try
            {
                GameItem note = PreBuiltItemHelper.CreateHandnote(Tx.T("lunp_note_body"), Tx.T("lunp_note_title"),
                    LocHelper.GetLocalizedClientName("name_lun"), 2);
                PlayerStore.Instance.AddDirectSellingItemToTableMiddle(note, true);
            }
            catch (Exception e) { LunSirMod.LogError("note failed: " + e); }
            LunSirMod.Log("paid " + amount + " on day " + Today);
        }

        // ---------------- 交货类来访：仿卡特尔收梦尘 ----------------
        // 伦警官说完要求 → “放到柜台上吧” → [交货] 清点柜台、收走他要的东西（可以分多次交）→ [就这些了] 结算。
        // 柜台物品：EmporiumEntry.Instance.GetCountersItems()；收走 = SetItemOwned(false) + Destroy()（同原作 ConsumeDust）。
        static int Units(GameItem it) { return Math.Max(1, it.unitCount); }

        static string RealCondition(GameItem it, string category)
        {
            try
            {
                ItemFeature f = it.FindItemFeatureByID(category);
                if (f != null && f.realCondition != null) return f.realCondition.identifier;
            }
            catch { }
            return null;
        }

        static List<GameItem> CounterItems()
        {
            List<GameItem> r = new List<GameItem>();
            try
            {
                List<GameItem> l = EmporiumEntry.Instance.GetCountersItems();
                if (l != null) foreach (GameItem it in l) if (it != null) r.Add(it);
            }
            catch (Exception e) { LunSirMod.LogError("counter read failed: " + e); }
            return r;
        }

        static void Take(GameItem it)
        {
            try { GeneralHelper.SetItemOwned(it, false); } catch { }
            try { if (it.parentInventory != null) it.Destroy(); } catch (Exception e) { LunSirMod.LogError("take failed: " + e); }
        }

        static void AddUnique(List<string> list, string line) { if (!list.Contains(line)) list.Add(line); }

        // 一轮“交货 / 就这些了”：submit 处理柜台并写回应；finish 结算并写收尾台词
        static void AddHandoverChoices(StoreClient c, Dialogue prompt, Action<List<string>> submit, Action<List<string>> finish)
        {
            Dialogue give = Player(Tx.T("lunp_choice_submit"));
            AddChoice(prompt, give, delegate
            {
                List<string> reply = new List<string>();
                try { submit(reply); } catch (Exception e) { LunSirMod.LogError("submit failed: " + e); }
                if (reply.Count == 0) reply.Add(Tx.T("lunp_nothing"));
                reply.Add(Tx.T("lunp_more"));
                Dialogue ask = Chain(give.NextDialogue(), c.displayName, reply.ToArray());
                AddHandoverChoices(c, ask, submit, finish);
            }, null);
            Dialogue stop = Player(Tx.T("lunp_choice_done"));
            AddChoice(prompt, stop, delegate
            {
                List<string> reply = new List<string>();
                try { finish(reply); } catch (Exception e) { LunSirMod.LogError("finish failed: " + e); }
                if (reply.Count == 0) reply.Add(Tx.T("lunr_pro_bye"));
                LeaveAfter(Chain(stop.NextDialogue(), c.displayName, reply.ToArray()), null);
            }, null);
        }

        static StoreClient NewHandoverClient(string id, List<string> opening, Action<List<string>> submit, Action<List<string>> finish)
        {
            StoreClient c = NewLun(id, 5);
            c.dismissable = false;   // 同卡特尔接头人：不能打发走，要交货或说“就这些了”
            opening.Add(Tx.T("lunp_put_counter"));
            Dialogue prompt = Chain(c.mainDialogue, c.displayName, opening.ToArray());
            AddHandoverChoices(c, prompt, submit, finish);
            return c;
        }

        // 清单上的奢侈品（交香烟、交奢侈品两次都收）
        static readonly string[] LuxIds = { "black_injector", "large_purple_injector", "blue_blood_bag",
                                            "bottled_water_premium", "neuroactive_perfume", "skincare_cream" };

        static bool IsLuxFood(GameItem it)
        {
            return it.IsGameItemType("LUXURY_ITEM") && (it.IsGameItemType("FOOD") || it.IsGameItemType("BREVAGE"));
        }

        static int LuxIndex(GameItem it)
        {
            for (int i = 0; i < LuxIds.Length; i++)
                if (it.identifier == LuxIds[i])
                {
                    string rc = i == 1 ? RealCondition(it, "CATEGORY_GENUINE_INJECTOR") : null;
                    if (rc != null && rc != "genuineInjector") return -1;   // 过期、失效、赝品免疫宁不算
                    return i;
                }
            return -1;
        }

        static int LuxCount()
        {
            int mask = Data.I("lux_mask", 0), n = 0;
            for (int i = 0; i < LuxIds.Length; i++) if ((mask & (1 << i)) != 0) n++;
            if (Data.I("lux_food", 0) > 800) n++;
            return n;
        }

        // 收柜台上清单里的奢侈品；返回收了几件
        static int TakeLuxFromCounter(List<string> reply)
        {
            int taken = 0;
            foreach (GameItem it in CounterItems())
            {
                int idx = LuxIndex(it);
                if (idx >= 0)
                {
                    int mask = Data.I("lux_mask", 0);
                    if ((mask & (1 << idx)) != 0) { AddUnique(reply, Tx.T("lunp_lux_dup")); continue; }
                    Data.I("lux_mask", mask | (1 << idx), true);
                    Take(it); taken++;
                }
                else if (IsLuxFood(it))
                {
                    if (Data.I("lux_food", 0) > 800) { AddUnique(reply, Tx.T("lunp_lux_food_full")); continue; }
                    Data.I("lux_food", Data.I("lux_food", 0) + (int)(it.unitValue * Units(it)), true);
                    Take(it); taken++;
                }
            }
            return taken;
        }

        // ⑤ D+3 香烟：真品、赝品各一包（最多收两包）；清单上的奢侈品也可以先交
        static StoreClient CigVisit()
        {
            List<string> open = new List<string>(K("lunp_cig_1", "lunp_cig_2", "lunp_cig_3"));
            return Done(NewHandoverClient(VCIG, open, delegate (List<string> reply)
            {
                bool gotCig = false;
                foreach (GameItem it in CounterItems())
                {
                    if (it.identifier != "packet_red_cigarette") continue;
                    if (Data.I("cig_g", 0) + Data.I("cig_f", 0) >= 2) { AddUnique(reply, Tx.T("lunp_cig_extra")); continue; }
                    if (RealCondition(it, "CATEGORY_GENUINE_CIGARETTE") == "counterfeitCigarette") Data.I("cig_f", Data.I("cig_f", 0) + 1, true);
                    else Data.I("cig_g", Data.I("cig_g", 0) + 1, true);
                    Take(it); gotCig = true;
                }
                if (gotCig) reply.Insert(0, Tx.T(Data.I("cig_g", 0) + Data.I("cig_f", 0) >= 2 ? "lunp_cig_got" : "lunp_cig_one"));
                if (TakeLuxFromCounter(reply) > 0)
                {
                    reply.Add(Tx.T("lunp_lux_early"));
                    reply.Add(Tx.T("lunp_lux_progress", LuxCount()));
                }
            }, delegate (List<string> reply)
            {
                reply.Add(Tx.T(Data.I("cig_g", 0) + Data.I("cig_f", 0) == 0 ? "lunp_cig_none" : "lunp_cig_taken"));
                FinishCig();
            }));
        }

        static void FinishCig()
        {
            if (Data.Stage != "paid") return;
            bool ok = Data.I("cig_g", 0) >= 1 && Data.I("cig_f", 0) >= 1;
            Data.I("pts_cig", ok ? 3 : 0, true);
            Data.Stage = "cig";
            LunSirMod.Log("cig genuine " + Data.I("cig_g", 0) + " fake " + Data.I("cig_f", 0) + " -> " + (ok ? 3 : 0));
        }

        // ⑥ D+5 奢侈品：7 项任交 4 项（交香烟时已交的也算）
        static StoreClient LuxVisit()
        {
            if (Data.Stage == "paid") FinishCig();
            List<string> open = new List<string>(K("lunp_lux_1", "lunp_lux_2", "lunp_lux_3"));
            if (LuxCount() > 0) open.Add(Tx.T("lunp_lux_progress", LuxCount()));
            return Done(NewHandoverClient(VLUX, open, delegate (List<string> reply)
            {
                if (TakeLuxFromCounter(reply) > 0)
                {
                    reply.Insert(0, Tx.T("lunp_lux_item"));
                    reply.Add(Tx.T("lunp_lux_progress", LuxCount()));
                }
            }, delegate (List<string> reply)
            {
                reply.Add(Tx.T(LuxCount() >= 4 ? "lunp_lux_enough" : "lunp_lux_short"));
                FinishLux();
            }));
        }

        static readonly int[] ChanceByPoints = { 0, 0, 10, 25, 45, 65, 85 };   // ≥7 = 100

        static void FinishLux()
        {
            if (Data.Stage == "paid") FinishCig();
            if (Data.Stage != "cig") return;
            int pts = Data.I("pts_cig", 0) + LuxCount() + (Data.B("bbq") ? 1 : 0);
            int chance = pts >= 7 ? 100 : ChanceByPoints[Math.Max(0, pts)];
            bool win = new System.Random().Next(100) < chance;   // 在这里就定结果，防读档重掷
            Data.B("win", win);
            Data.I("pts", pts, true);
            Data.Stage = "lux";
            LunSirMod.Log("points " + pts + " (cig " + Data.I("pts_cig", 0) + ", lux " + LuxCount() + ") chance " + chance + "% -> " + (win ? "WIN" : "LOSE"));
        }

        // ---------------- ⑦⑧ D+7 结果 ----------------
        static StoreClient ResultVisit()
        {
            bool win = Data.B("win");
            StoreClient c = NewLun(VRES, 5);
            Dialogue last = win
                ? Chain(c.mainDialogue, c.displayName, WinLines())
                : Chain(c.mainDialogue, c.displayName, K("lunp_lose_1", "lunp_lose_2", "lunp_lose_3", "lunp_lose_4", "lunp_lose_5"));
            last.SetEndAction(delegate { ApplyResult(); });
            if (win) MakeReportable(c);
            c.CompleteClientCreation(false);
            return c;
        }

        static void ApplyResult()
        {
            if (Data.Stage != "lux") return;
            bool win = Data.B("win");
            Data.Stage = win ? "win" : "lose";
            Data.B("protect", win);
            Data.I("week", 0, true); Data.I("miss", 0, true);
            LunSirMod.Log("result applied: " + Data.Stage);
        }

        // ---------------- ⑩ 每周三索要麻醉品（仿卡特尔：按平均纯度判） ----------------
        static readonly int[,] DemandCount = { { 6, 9, 12 }, { 9, 14, 18 }, { 12, 18, 24 }, { 15, 23, 30 } };

        static int Band(int week) { return week <= 2 ? 0 : (week <= 4 ? 1 : 2); }
        static int Need(int week) { return DemandCount[Tier(), Band(week)]; }
        static int MinPurity(int week)
        {
            int b = Band(week);
            if (b == 0) return 60;
            if (b == 1) return 80;
            return Tier() >= 3 ? 99 : 90;
        }
        static string GradeName(int purity) { return Tx.T("lunp_grade_" + purity); }

        static int DoseValue(GameItem it)
        {
            if (it.identifier == "dream_dust") return 1;
            if (it.identifier == "fanta_pill") return 3;
            return 0;
        }

        static GameInventory DreamDustBoxContents(GameItem box)
        {
            string id = box.identifier;
            if (id == null || (!id.StartsWith("pps_med_pack_dream_dust_", StringComparison.Ordinal)
                && !id.StartsWith("pps_dream_dust_box_", StringComparison.Ordinal)))
                return null;
            if (box.contentWindow == null || LockHelper.IsCurrentlyLocked(box))
                return null;
            return box.contentWindow.childElement as GameInventory;
        }

        static int TakeDemandMedicine(GameItem item, int doseValue)
        {
            int units = Units(item);
            int doses = doseValue * units;
            double purity = 0;
            try { purity = ChemicalProductHelper.GetPurity(item); } catch { }
            Take(item);
            if (item.parentInventory != null) return 0;
            Data.I("dem_got", Data.I("dem_got", 0) + doses, true);
            Data.I("dem_psum", Data.I("dem_psum", 0) + (int)Math.Round(purity * 100 * doses), true);
            PlayerStore.Instance.storeClientData.lunAddictionLevel += 2 * units;
            return doses;
        }

        static int TakeDreamDustBox(GameItem box, GameInventory contents)
        {
            int doses = 0;
            // Taking a vial removes it from the live inventory.
            foreach (GameItem vial in contents.childItems.ToArray())
                if (vial.identifier == "dream_dust" && vial.unitCount > 0 && vial.parentInventory == contents)
                    doses += TakeDemandMedicine(vial, 1);
            if (doses > 0 && contents.childItems.Count == 0)
                Take(box);
            return doses;
        }

        static double AvgPurity()
        {
            int got = Data.I("dem_got", 0);
            return got > 0 ? Data.I("dem_psum", 0) / 100.0 / got : 0;
        }

        static StoreClient DemandVisit()
        {
            int sp = bountyToday;
            int week = Data.I("week", 0) + 1;
            int need = Need(week), minP = MinPurity(week);
            Data.I("dem_week", week, true);
            Data.I("dem_got", 0, true);
            Data.I("dem_psum", 0, true);
            Data.I("dem_open", Today, true);

            List<string> open = new List<string>();
            open.Add(Tx.T("lunp_dem_1"));
            BmOpening(open);
            if (week == 3 || week == 5) open.Add(Tx.T("lunp_dem_raise", need, GradeName(minP)));
            open.Add(Tx.T("lunp_dem_2"));
            open.Add(Tx.T("lunp_dem_3", need, GradeName(minP)));
            open.Add(Tx.T("lunp_dem_4"));

            StoreClient c = NewHandoverClient(VDEM, open, delegate (List<string> reply)
            {
                int doses = 0;
                foreach (GameItem it in CounterItems())
                {
                    if (Data.I("bm_stage", 0) == 2 && IsEvidence(it))
                    {
                        Take(it);
                        Data.I("bm_stage", 3, true);
                        Data.B("dem_waive", true);
                        reply.Insert(0, Tx.T("lunp_bm_got"));
                        LunSirMod.Log("evidence handed over");
                        continue;
                    }
                    GameInventory contents = DreamDustBoxContents(it);
                    if (contents != null)
                    {
                        doses += TakeDreamDustBox(it, contents);
                        continue;
                    }
                    int v = DoseValue(it);
                    if (v == 0) { if (it.IsGameItemType("NARCOTIC")) AddUnique(reply, Tx.T("lunp_dem_wrong")); continue; }
                    doses += TakeDemandMedicine(it, v);
                }
                if (doses > 0) reply.Insert(0, Tx.T("lunp_dem_progress", doses, Data.I("dem_got", 0)));
            }, delegate (List<string> reply)
            {
                FinishDemand(reply);
                if (Data.Stage == "win") SerpicoAfterDemand(reply, sp);
            });
            MakeReportable(c);
            return Done(c);
        }

        // 结算这一周：先验纯度（卡特尔同款档位），再看份数
        //   平均纯度 ≤ 要求/4 → “糊弄”，这周不算；≤ 要求−5 → 纯度不够但收下；≤ 要求+10 → 成色还行；更高 → 成色真不错
        static void FinishDemand(List<string> reply)
        {
            if (Data.I("dem_open", 0) == 0) return;
            int week = Data.I("dem_week", 1);
            if (Data.B("dem_waive"))   // 交了塞尔皮科的证据：这周免收
            {
                Data.B("dem_waive", false);
                reply.Add(Tx.T("lunp_bm_waive_1"));
                reply.Add(Tx.T("lunp_bm_waive_2"));
                Data.I("dem_open", 0, true);
                Data.I("week", week, true);
                Data.I("miss", 0, true);
                LunSirMod.Log("demand week " + week + " waived (evidence)");
                return;
            }
            int need = Need(week), minP = MinPurity(week);
            int got = Data.I("dem_got", 0);
            double avg = AvgPurity();
            bool scam = false;
            if (got == 0) reply.Add(Tx.T("lunp_dem_none"));
            else
            {
                reply.Add(Tx.T("lunp_dem_check"));
                reply.Add(Tx.T("lunp_dem_pause"));
                if (avg <= minP / 4) { scam = true; reply.Add(Tx.T("lunp_dem_scam_1")); reply.Add(Tx.T("lunp_dem_scam_2")); }
                else if (avg <= minP - 5) { reply.Add(Tx.T("lunp_dem_lowp_1")); reply.Add(Tx.T("lunp_dem_lowp_2")); }
                else if (avg <= minP + 10) reply.Add(Tx.T("lunp_dem_goodp"));
                else reply.Add(Tx.T("lunp_dem_highp"));
            }
            bool enough = !scam && got >= need;
            int misses = enough ? 0 : Data.I("miss", 0) + 1;
            if (enough) reply.Add(Tx.T("lunp_dem_done"));
            else if (misses >= 3) reply.AddRange(K("lunp_dem_revoke_1", "lunp_dem_revoke_2", "lunp_dem_revoke_3", "lunp_dem_revoke_4", "lunp_dem_revoke_5"));
            else reply.Add(Tx.T(misses == 2 ? "lunp_dem_short2" : "lunp_dem_short1"));

            Data.I("dem_open", 0, true);
            Data.I("week", week, true);
            Data.I("miss", misses, true);
            if (misses >= 3)
            {
                Data.B("protect", false);
                Data.Stage = "end";
                LunSirMod.Log("protection revoked after 3 misses");
            }
            LunSirMod.Log("demand week " + week + " got " + got + "/" + need + " avg purity " + avg.ToString("0.0") + "/" + minP
                + (scam ? " (scam)" : "") + " misses " + misses);
        }

        // ---------------- ⑪ 成功路线里举报他 ----------------
        static void MakeReportable(StoreClient c)
        {
            c.arrestable = true;
            c.nonDismissableArrestable = true;   // 交货来访不能打发走，要这个标记才能按警报（同原作勒索者）
            c.SetWanted(0, "", true);
            c.reputationPenalty = 0;
            Dialogue d = new Dialogue();
            c.customOnArrestDialogue = d;
            d = Chain(d, "CLIENT", Tx.T("lunp_rep_1")).NextDialogue();
            d = Chain(d, "SEC", Tx.T("lunp_rep_sec_1")).NextDialogue();
            d = Chain(d, "CLIENT", Tx.T("lunp_rep_2")).NextDialogue();
            d = Chain(d, "SEC", Tx.T("lunp_rep_sec_2")).NextDialogue();
            d = Chain(d, "CLIENT", Tx.T("lunp_rep_3"), Tx.T("lunp_rep_4"), Tx.T("lunp_rep_5"));
            d.SetEndAction(delegate
            {
                try
                {
                    Data.B("protect", false);   // 这次盘查起保护失效
                    Data.Stage = "end";
                    Data.I("dem_open", 0, true);
                    StoreReputation.ModReputationRaw("FACTION_SECURITY", -150, true);
                    Data.I("care_day", -1, true);   // 报复性盘查不算“自己人”
                    Patch_CreateInspectionClient.Suppress = true;
                    StoreClient insp;
                    try { insp = StoreClientList.CreateInspectionClient(0, false); }   // 0 = 最严的“治安部盘查员”
                    finally { Patch_CreateInspectionClient.Suppress = false; }
                    ModHelper.SetClientSource(insp, LunSirMod.ModId);
                    // 开场前两句换成“伦长官特意关照”；第三句（打开货舱门…）挂着开始盘查的动作，保留原样
                    try
                    {
                        insp.mainDialogue.SetText("CLIENT", Tx.T("lunp_insp_1"));
                        if (insp.mainDialogue.nextDialogue != null) insp.mainDialogue.nextDialogue.SetText("CLIENT", Tx.T("lunp_insp_2"));
                    }
                    catch { }
                    DropQueuedInspectors(PlayerStore.Instance.storeClientManager);   // 当天原作已排的例行盘查让位
                    PlayerStore.Instance.storeClientManager.AddNextClient(insp);
                    LunSirMod.Log("reported in success route: -150 security rep, inspection queued");
                }
                catch (Exception e) { LunSirMod.LogError("report event failed: " + e); }
                try { StoreUIManager.Instance.OnArrestDialoguePlayed(); } catch { }
            });
        }

        // ---------------- ⑫ 塞尔皮科线交汇（只在升职成功、伦Sir还在每周来访时） ----------------
        // 原作天数：SerpicoStoryline.Serpico5Day（警官悬赏 300）、OfficerDay（悬赏 600）、DocumentDay（三选一）、
        // DocumentNewsDay（新闻）、ConclusionDay（结局）。serpicoDocumentChoice：1 革命军 2 黑市 3 治安部 4 被举报。
        [ThreadStatic] static int bountyToday;   // 0 无；5 第一次悬赏；12 悬赏涨到 600

        static bool LunActive()
        {
            return Data.Stage == "win" && Data.Protect && Today > Data.I("pay_day", 0) + 7;
        }

        static string[] WinLines()
        {
            List<string> l = new List<string>(K("lunp_win_1", "lunp_win_2", "lunp_win_3", "lunp_win_4", "lunp_win_5", "lunp_win_6", "lunp_win_6b", "lunp_win_6c", "lunp_win_6d"));
            try
            {
                if (Today >= SerpicoStoryline.Serpico1Day && Today < SerpicoStoryline.Serpico5Day) l.Add(Tx.T("lunp_win_sp"));
            }
            catch { }
            l.Add(Tx.T("lunp_win_7"));
            return l.ToArray();
        }

        // 每天：记下塞尔皮科把证据交给了谁（被举报会把 choice 改成 4，所以另存一份）；治安部结局 → 伦Sir被起诉
        static void SerpicoDaily()
        {
            StoreClientData sd = PlayerStore.Instance.storeClientData;
            int ch = sd.serpicoDocumentChoice;
            if (ch >= 1 && ch <= 3) Data.I("sp_choice", ch, true);
            if (LunActive() && Data.I("sp_choice", 0) == 3 && Today >= SerpicoStoryline.DocumentNewsDay)
            {
                EndLun("lunp_sp_sec_log");
                LunSirMod.Log("serpico gave the ledger to Security: Lun indicted, storyline ended");
            }
        }

        static void EndLun(string nightLogKey)
        {
            Data.B("protect", false);
            Data.Stage = "end";
            Data.I("dem_open", 0, true);
            try { PlayerStore.Instance.AddNightLog(Tx.T(nightLogKey), "c94f4f"); } catch { }
        }

        // 原作当天排了悬赏警官 → 移出队列，由伦Sir本人来说
        static int TakeOverSerpicoOfficer(StoreClientManager mgr)
        {
            if (!LunActive()) return 0;
            int kind = 0; string id = null;
            if (Today == SerpicoStoryline.Serpico5Day) { kind = 5; id = "serpico5"; }
            else if (Today == SerpicoStoryline.OfficerDay) { kind = 12; id = "serpicoOfficerReturn"; }
            if (id == null) return 0;
            List<StoreClient> stack = mgr.GetClientStack();
            if (stack == null) return 0;
            int removed = stack.RemoveAll(delegate (StoreClient x) { return x != null && x.identifier == id; });
            if (removed == 0) return 0;
            LunSirMod.Log("day " + Today + ": replaced " + id + " with Lun");
            return kind;
        }

        static void AddBountyLines(List<string> l, int kind)
        {
            if (kind == 5)
            {
                l.AddRange(K("lunp_sp5_1", "lunp_sp5_2", "lunp_sp5_3", "lunp_sp5_4", "lunp_sp5_5", "lunp_sp5_6"));
                l.Add(Tx.T("lunp_sp5_7", 300));
                l.Add(Tx.T("lunp_sp5_8"));
            }
            else if (kind == 12)
            {
                l.AddRange(K("lunp_sp12_1", "lunp_sp12_2"));
                l.Add(Tx.T("lunp_sp12_3", 600));
                if (Data.B("sp_georgio")) l.AddRange(K("lunp_sp12_geo_1", "lunp_sp12_geo_2"));
                else if (PlayerStore.Instance.storeClientData.serpicoFoodKcal > 0) l.AddRange(K("lunp_sp12_self_1", "lunp_sp12_self_2"));
                l.Add(Tx.T("lunp_sp12_4"));
            }
        }

        static StoreClient BountyVisit(int kind)
        {
            StoreClient c = NewLun(VSP, 5);
            List<string> l = new List<string>();
            l.Add(Tx.T("lunp_sp_solo"));
            AddBountyLines(l, kind);
            Chain(c.mainDialogue, c.displayName, l.ToArray());
            MakeReportable(c);
            return Done(c);
        }

        // 收完样品之后：双倍赏金、塞尔皮科的下场、悬赏、买回证据的期限
        static void SerpicoAfterDemand(List<string> reply, int bountyKind)
        {
            StoreClientData sd = PlayerStore.Instance.storeClientData;
            int bonus = 0;
            if (sd.serpicoReported && !Data.B("sp_bonus6")) { Data.B("sp_bonus6", true); bonus += 300; }
            if (sd.serpicoDocumentChoice == 4 && !Data.B("sp_bonus4")) { Data.B("sp_bonus4", true); bonus += 600; }
            if (bonus > 0)
            {
                PlayerStore.Instance.ModCash(bonus, true);
                reply.Add(Tx.T("lunp_sp_bonus_1"));
                reply.Add(Tx.T("lunp_sp_bonus_2", bonus));
                LunSirMod.Log("serpico bounty matched: +" + bonus);
            }
            if (!sd.serpicoReported && sd.serpicoLetterDelivered && !SerpicoStoryline.IsFed()
                && Today > SerpicoStoryline.OutcomeFoodDay && !Data.B("sp_dead_said"))
            {
                Data.B("sp_dead_said", true);
                reply.AddRange(K("lunp_sp_dead_1", "lunp_sp_dead_2"));
            }
            if (Data.I("sp_choice", 0) == 1 && Today >= SerpicoStoryline.DocumentNewsDay && !Data.B("sp_rev_said"))
            {
                Data.B("sp_rev_said", true);
                reply.AddRange(K("lunp_sp_rev_1", "lunp_sp_rev_2", "lunp_sp_rev_3"));
            }
            if (bountyKind != 0)
            {
                reply.Add(Tx.T("lunp_sp_more"));
                AddBountyLines(reply, bountyKind);
            }
            int bm = Data.I("bm_stage", 0);
            if ((bm == 1 || bm == 2) && Today >= Data.I("bm_deadline", 0))
            {
                reply.AddRange(K("lunp_bm_fail_1", "lunp_bm_fail_2", "lunp_bm_fail_3"));
                BmFail(false);
            }
        }

        // ---------------- ⑬ 证据卖给了黑市：要玩家买回来 ----------------
        // bm_stage：0 无 1 已要求 2 已买到 3 已交 9 没交上
        static int BuyBackPrice() { return 1200 + 300 * Tier(); }

        static void BmOpening(List<string> open)
        {
            int bm = Data.I("bm_stage", 0);
            if (bm == 0 && Data.I("sp_choice", 0) == 2 && Today > SerpicoStoryline.ConclusionDay)
            {
                Data.I("bm_stage", 1, true);
                Data.I("bm_deadline", Today + 14, true);
                Data.I("bm_next", Today + 1, true);
                open.AddRange(K("lunp_bm_1", "lunp_bm_2", "lunp_bm_3", "lunp_bm_4", "lunp_bm_5", "lunp_bm_6", "lunp_bm_7"));
                LunSirMod.Log("buy-back requested, deadline day " + (Today + 14));
            }
            else if (bm == 1 || bm == 2)
            {
                int left = Data.I("bm_deadline", 0) - Today;
                open.Add(left <= 0 ? Tx.T("lunp_bm_remind_last") : Tx.T("lunp_bm_remind", left));
            }
        }

        static void BmFail(bool missedVisit)
        {
            Data.I("bm_stage", 9, true);
            EndLun("lunp_bm_fail_log");
            LunSirMod.Log("buy-back failed" + (missedVisit ? " (deadline passed)" : "") + ": Lun indicted, storyline ended");
        }

        static string EvTitle(bool zh) { return zh ? "塞尔皮科的证据" : "Serpico's Evidence"; }

        static bool IsEvidence(GameItem it)
        {
            try
            {
                if (it == null || it.identifier != "handnote") return false;
                TagState t = it.GetTagReadonly("HANDNOTE_TITLE");
                if (t == null) return false;
                string s = t.GetString();
                return s == Tx.T("lunp_ev_title") || s == EvTitle(true) || s == EvTitle(false);
            }
            catch { return false; }
        }

        static StoreClient PickBroker()
        {
            if (Data.I("bm_stage", 0) != 1 || !LunActive()) return null;
            if (Today < Data.I("bm_next", 0) || Today >= Data.I("bm_deadline", 0)) return null;
            Data.I("bm_next", Today + 2, true);
            return BrokerVisit();
        }

        static StoreClient BrokerVisit()
        {
            int price = BuyBackPrice();
            StoreClient c = new StoreClient();
            c.identifier = VBR;
            c.displayName = Tx.T("lunp_name_broker");
            string sprite = Data.S("bm_sprite");
            if (sprite == "") { sprite = SpriteDict.GetRandomBMMaleSpriteName(); Data.S("bm_sprite", sprite); }
            c.spriteName = sprite;
            StoreClientFactionSetup.InitBlackMarket(c);
            c.clientIntent = (StoreClient.ClientIntent)5;
            c.arrestable = false;
            c.isNoContributeToEvidence = true;
            string n = c.displayName;
            Dialogue last = Chain(c.mainDialogue, n, Tx.T("lunp_br_1"), Tx.T("lunp_br_2"), Tx.T("lunp_br_3", price));

            Dialogue buy = Player(Tx.T("lunp_br_choice_buy", price));
            buy.NextDialogue().SetText(n, Tx.T("lunp_br_buy"));
            AddChoice(last, buy, delegate
            {
                if (Data.I("bm_stage", 0) != 1 || PlayerStore.Instance.GetCash() < price) return;
                PlayerStore.Instance.ModCash(-price, true);
                Data.I("bm_stage", 2, true);
                try
                {
                    GameItem ev = PreBuiltItemHelper.CreateHandnote(Tx.T("lunp_ev_body"), Tx.T("lunp_ev_title"),
                        LocHelper.GetLocalizedClientName("name_serpico"), 2);
                    PlayerStore.Instance.AddDirectSellingItemToTableMiddle(ev, true);
                }
                catch (Exception e) { LunSirMod.LogError("evidence note failed: " + e); }
                LunSirMod.Log("evidence bought for " + price);
            }, delegate { return PlayerStore.Instance.GetCash() >= price; });

            Dialogue no = Player(Tx.T("lunp_br_choice_no"));
            no.NextDialogue().SetText(n, Tx.T("lunp_br_no"));
            AddChoice(last, no, delegate { }, null);
            return Done(c);
        }

        // ================= 救赎线 =================
        // 入口：第 L+19 天（默认 30）伦Sir药瘾 ≤ 0（给过赛纳普斯 / 没卖过药）、未被捕。
        // stage：r_intro → r_task（线人，办案记录）→ r_trust（满 3 分）→ 按塞尔皮科结局：r_witness（证据交治安部）→ ra / rb；其余 → end
        const string RV30 = "lunrVisit30", RV31 = "lunrTask", RVCHK = "lunrCheck", RVRES = "lunrResult", RV45 = "lunrSerpico",
                     RVEND = "lunrEnding", RVPRO = "lunrPromotion", RVWA = "lunrFile", RVWB = "lunrSeized", RVSAVE = "lunrSaved";

        static bool RedeemAvailable()
        {
            StoreClientData d = PlayerStore.Instance.storeClientData;
            if (d.officerLunArrested) return false;
            return d.lunAddictionLevel <= 0;
        }

        static StoreClient RPick()
        {
            string st = Data.Stage; int day = Today;
            if (st == "r_intro") return day == L + 20 ? RVisit31() : null;
            if (st == "r_task")
            {
                if (day == L + 23) return RCheckVisit(false);
                if (day == L + 26) return RCheckVisit(true);
                if (day == L + 27) return RResultVisit();
                return null;
            }
            if (st == "r_trust")
            {
                if (day <= L + 27) return null;
                if (RReported()) { RReportedQueue(PlayerStore.Instance.storeClientManager, false); return null; }
                StoreClient e = REndingVisit();
                if (e != null) return e;
                if (day == SerpicoStoryline.Serpico5Day && !Data.B("r45")) return RVisit45();
                return null;
            }
            if (st == "r_witness") return day >= Data.I("r_promo", 0) ? RPromoVisit() : null;
            if ((st == "ra" || st == "rb") && !Data.B("r_saved") && day >= Data.I("r_next", 0) && IsWednesday(day)) return RWeeklyVisit();
            return null;
        }

        // ---- ⑭ 第 30、31 天 ----
        static StoreClient RVisit30()
        {
            StoreClient c = NewLun(RV30, 5);
            bool syn = PlayerStore.Instance.storeClientData.lunAddictionLevel < 0;   // 赛纳普斯 −10
            List<string> l = new List<string>();
            l.Add(Tx.T("lunr_d30_1"));
            l.AddRange(syn ? K("lunr_d30_syn_1", "lunr_d30_syn_2", "lunr_d30_syn_3") : K("lunr_d30_clean_1", "lunr_d30_clean_2", "lunr_d30_clean_3"));
            l.AddRange(K("lunr_d30_3", "lunr_d30_4", "lunr_d30_5", "lunr_d30_6", "lunr_d30_7", "lunr_d30_8", "lunr_d30_9"));
            Chain(c.mainDialogue, c.displayName, l.ToArray()).SetEndAction(delegate { if (Data.Stage == "") Data.Stage = "r_intro"; });
            return Done(c);
        }

        static StoreClient RVisit31()
        {
            StoreClient c = NewLun(RV31, 5);
            string n = c.displayName;
            Dialogue last = Chain(c.mainDialogue, n, K("lunr_d31_1", "lunr_d31_2", "lunr_d31_3", "lunr_d31_4", "lunr_d31_5", "lunr_d31_5b", "lunr_d31_5c", "lunr_d31_6"));
            Dialogue yes = Player(Tx.T("lunr_choice_help"));
            yes.NextDialogue().SetText(n, Tx.T("lunr_help"));
            AddChoice(last, yes, delegate
            {
                Data.Stage = "r_task";
                foreach (string k in RKeys) Data.I(k, 0, true);
                Data.B("r_box", false);
            }, null);
            Dialogue no = Player(Tx.T("lunr_choice_no"));
            no.NextDialogue().SetText(n, Tx.T("lunr_no"));
            AddChoice(last, no, delegate { Data.Stage = "end"; }, null);
            return Done(c);
        }

        // ---- 办案记录：通缉犯 1 分／违禁品每 500 信用点 1 分／物证柜 1 分 ----
        static readonly string[] RKeys = { "r_wanted", "r_val", "r_awarded", "r_promo", "r_next", "r_save_day" };
        static int RPoints() { return Data.I("r_wanted", 0) + Data.I("r_val", 0) / 500 + (Data.B("r_box") ? 1 : 0); }

        public static bool RCounting { get { return Data.Ready && Data.Stage == "r_task" && Today <= L + 26; } }

        // 每得 1 分额外 +5 治安部声望（原作举报一次的量）
        public static void RAward()
        {
            int pts = RPoints(), done = Data.I("r_awarded", 0);
            if (pts <= done) return;
            try { StoreReputation.ModSecReputation(5 * (pts - done)); } catch { }
            Data.I("r_awarded", pts, true);
            LunSirMod.Log("redeem cases " + pts + " (+" + (5 * (pts - done)) + " security rep)");
        }

        static bool IsEvidenceLocker(GameItem it)
        {
            try { return it.identifier == "evidence_box" && LockHelper.IsCurrentlyLocked(it); } catch { return false; }
        }

        static StoreClient RCheckVisit(bool last)
        {
            List<string> open = new List<string>();
            open.Add(Tx.T(last ? "lunr_chk_last" : "lunr_chk_1"));
            open.Add(Tx.T("lunr_chk_pts", RPoints()));
            StoreClient c = NewHandoverClient(RVCHK, open, delegate (List<string> reply)
            {
                int val = 0;
                foreach (GameItem it in CounterItems())
                {
                    if (it.identifier == "evidence_box")
                    {
                        if (Data.B("r_box")) { AddUnique(reply, Tx.T("lunr_box_dup")); continue; }
                        if (!IsEvidenceLocker(it)) continue;
                        Data.B("r_box", true); Take(it); reply.Add(Tx.T("lunr_got_box"));
                        continue;
                    }
                    if (!it.IsTag("CONTRABAND_ITEM_TAG")) continue;
                    if (it.IsTag("STOLEN_TAG")) { AddUnique(reply, Tx.T("lunr_stolen")); continue; }
                    val += (int)(it.unitValue * Units(it));
                    Take(it);
                }
                if (val > 0)
                {
                    Data.I("r_val", Data.I("r_val", 0) + val, true);
                    reply.Add(Tx.T("lunr_got_cb", val));
                }
                RAward();
                if (reply.Count > 0)
                {
                    reply.Add(Tx.T("lunr_progress", RPoints()));
                    if (RPoints() < 3) reply.Add(Tx.T("lunr_val_left", 500 - Data.I("r_val", 0) % 500));
                }
            }, delegate (List<string> reply)
            {
                reply.Add(Tx.T(RPoints() >= 3 ? "lunr_chk_enough" : "lunr_chk_bye"));
            });
            return Done(c);
        }

        static StoreClient RResultVisit()
        {
            StoreClient c = NewLun(RVRES, 5);
            bool ok = RPoints() >= 3;
            List<string> l = new List<string>(K("lunr_res_1", "lunr_res_2", "lunr_res_3"));
            l.AddRange(ok ? K("lunr_res_ok_1", "lunr_res_ok_2") : K("lunr_res_fail_1", "lunr_res_fail_2"));
            Chain(c.mainDialogue, c.displayName, l.ToArray()).SetEndAction(delegate { RApplyResult(); });
            return Done(c);
        }

        static void RApplyResult()
        {
            if (Data.Stage != "r_task") return;
            Data.Stage = RPoints() >= 3 ? "r_trust" : "end";
            LunSirMod.Log("redeem result: " + RPoints() + " cases -> " + Data.Stage);
        }

        // ---- ⑯ 塞尔皮科 ----
        static StoreClient RVisit45()
        {
            StoreClient c = NewLun(RV45, 5);
            Chain(c.mainDialogue, c.displayName, K("lunr_45_1", "lunr_45_2", "lunr_45_3", "lunr_45_4", "lunr_45_5", "lunr_45_6", "lunr_45_7"))
                .SetEndAction(delegate
                {
                    if (Data.B("r45")) return;
                    Data.B("r45", true);
                    PlayerStore.Instance.ModCash(150, true);
                });
            return Done(c);
        }

        // 结局后：按塞尔皮科的下场来一次；返回 null = 还没到时候
        static StoreClient REndingVisit()
        {
            StoreClientData sd = PlayerStore.Instance.storeClientData;
            string[] lines = null; string next = "end";
            if (RReported()) return null;   // 举报了塞尔皮科：见 RReportedQueue
            if (sd.serpicoLetterDelivered && !SerpicoStoryline.IsFed() && Today > SerpicoStoryline.OutcomeFoodDay)
                lines = K("lunr_dead_1", "lunr_dead_2", "lunr_dead_3", "lunr_dead_4");
            else if (Today > SerpicoStoryline.ConclusionDay)
            {
                int ch = Data.I("sp_choice", 0);
                if (ch == 3) { lines = K("lunr_sec_1", "lunr_sec_2", "lunr_sec_3", "lunr_sec_4", "lunr_sec_5"); next = "r_witness"; }
                else if (ch == 1) return RRevVisit();
                else if (ch == 2) lines = K("lunr_bm_1", "lunr_bm_2", "lunr_end_stay");
                else lines = K("lunr_lost_1", "lunr_lost_2", "lunr_end_stay");
            }
            if (lines == null) return null;
            StoreClient c = NewLun(RVEND, 5);
            string to = next;
            Chain(c.mainDialogue, c.displayName, lines).SetEndAction(delegate
            {
                if (Data.Stage != "r_trust") return;
                Data.Stage = to;
                if (to == "r_witness") Data.I("r_promo", Today + 3, true);
                LunSirMod.Log("redeem ending -> " + to);
            });
            return Done(c);
        }

        // ---- ⑱ 塞尔皮科投了革命军：留在治安部（+20 治安部声望，结束）／当革命军内线（stage rr） ----
        const string RVREV = "lunrRevolution", RVPROBE = "lunrProbe";
        static StoreClient RRevVisit()
        {
            StoreClient c = NewLun(RVREV, 5);
            c.dismissable = false;
            string n = c.displayName;
            Dialogue last = Chain(c.mainDialogue, n, K("lunr_revc_1", "lunr_revc_2", "lunr_revc_3", "lunr_revc_4", "lunr_revc_5"));
            Dialogue stay = Player(Tx.T("lunr_choice_stay"));
            LeaveAfter(Chain(stay.NextDialogue(), n, K("lunr_stay_1", "lunr_stay_2", "lunr_pro_bye")), null);
            AddChoice(last, stay, delegate
            {
                if (Data.Stage != "r_trust") return;
                Data.Stage = "end";
                try { StoreReputation.ModSecReputation(20); } catch { }
                LunSirMod.Log("redeem revolution ending: stays in Security (+20 sec rep)");
            }, null);
            Dialogue mole = Player(Tx.T("lunr_choice_mole"));
            LeaveAfter(Chain(mole.NextDialogue(), n, K("lunr_mole_1", "lunr_mole_2", "lunr_mole_3", "lunr_mole_4", "lunr_pro_bye")), null);
            AddChoice(last, mole, delegate
            {
                if (Data.Stage != "r_trust") return;
                Data.Stage = "rr";
                Data.I("r_probe_next", Today + 7, true);
                Data.I("r_probe_n", 0, true);
                try { StoreReputation.ModRevReputation(30); } catch { }
                LunSirMod.Log("redeem revolution ending: Lun becomes the Revolution's inside man (+30 rev rep)");
            }, null);
            return Done(c);
        }

        // 内务调查：选定内线 7 天后一次、再隔 14 天一次，共 2 次。先按最严的盘查员盘查，查完由同一人提议供出伦Sir。
        // 两次都掩护过去（每次 −5 治安部声望）→ 结案，不再来。
        static void RProbeQueue(StoreClientManager mgr, bool now)
        {
            if (Data.Stage != "rr" || Data.I("r_probe_n", 0) >= 2) return;
            if (!now && Today < Data.I("r_probe_next", 0)) return;
            if (Queued(mgr, RVPROBE)) return;
            int n = Data.I("r_probe_n", 0) + 1;
            Data.I("r_probe_n", n, true);
            Data.I("r_probe_next", Today + 14, true);

            DropQueuedInspectors(mgr);   // 当天原作已排的例行盘查让位，免得连查两次
            StoreClient insp;
            Patch_CreateInspectionClient.Suppress = true;
            try { insp = StoreClientList.CreateInspectionClient(0, false); }
            finally { Patch_CreateInspectionClient.Suppress = false; }
            string name = Tx.T("lunr_name_probe");
            try
            {
                insp.displayName = name;
                insp.mainDialogue.SetText("CLIENT", Tx.T("lunr_probe_1"));
                if (insp.mainDialogue.nextDialogue != null) insp.mainDialogue.nextDialogue.SetText("CLIENT", Tx.T("lunr_probe_insp"));
            }
            catch { }
            StoreClient follow = RProbeVisit(n >= 2, insp.spriteName);
            if (now) { mgr.AddNextClient(follow); mgr.AddNextClient(insp); }
            else { mgr.AddClient(insp); mgr.AddClient(follow); }
            LunSirMod.Log("day " + Today + ": internal affairs visit " + n + "/2 (inspection + questioning)");
        }

        static StoreClient RProbeVisit(bool final, string sprite)
        {
            StoreClient c = new StoreClient();
            c.identifier = RVPROBE;
            c.displayName = Tx.T("lunr_name_probe");
            c.spriteName = string.IsNullOrEmpty(sprite) ? SpriteDict.GetRandomSecSpriteName() : sprite;
            c.bubbleColor = "sec";
            StoreClientFactionSetup.InitSecurity(c);
            c.clientIntent = (StoreClient.ClientIntent)5;
            c.arrestable = false;
            c.dismissable = false;
            c.isNoContributeToEvidence = true;
            string n = c.displayName;
            Dialogue last = Chain(c.mainDialogue, n, K("lunr_probe_after", "lunr_probe_2", "lunr_probe_3", "lunr_probe_offer"));
            Dialogue cover = Player(Tx.T("lunr_choice_cover"));
            LeaveAfter(Chain(cover.NextDialogue(), "PLAYER", Tx.T("lunr_cover_p")).NextDialogue().SetText(n, Tx.T(final ? "lunr_cover_end" : "lunr_cover_1")), null);
            AddChoice(last, cover, delegate
            {
                try { StoreReputation.ModSecReputation(-5); } catch { }
                LunSirMod.Log("internal affairs: covered for Lun (-5 sec rep)" + (final ? ", case closed" : ""));
            }, null);
            Dialogue betray = Player(Tx.T("lunr_choice_betray"));
            LeaveAfter(Chain(betray.NextDialogue(), "PLAYER", Tx.T("lunr_betray_p")).NextDialogue().SetText(n, Tx.T("lunr_betray_1")), null);
            AddChoice(last, betray, delegate
            {
                if (Data.Stage != "rr") return;
                Data.Stage = "end";
                try { StoreReputation.ModSecReputation(20); } catch { }
                try { StoreReputation.ModRevReputation(-30); } catch { }
                try { PlayerStore.Instance.secData.ResetCrime(); } catch { }
                try { PlayerStore.Instance.AddNightLog(Tx.T("lunr_betray_log"), "c94f4f"); } catch { }
                LunSirMod.Log("internal affairs: gave up Lun, case dropped, storyline ended");
            }, null);
            return Done(c);
        }

        // ---- 举报了塞尔皮科：伦Sir亲自来严格盘查（暗格、上锁的箱子都查），查完断交 ----
        const string RVCUT = "lunrCutTies";
        static bool RReported()
        {
            StoreClientData sd = PlayerStore.Instance.storeClientData;
            return sd.serpicoReported || sd.serpicoDocumentChoice == 4;
        }

        static void RReportedQueue(StoreClientManager mgr, bool now)
        {
            if (Data.Stage != "r_trust" || Queued(mgr, RVCUT)) return;
            DropQueuedInspectors(mgr);   // 当天原作已排的例行盘查让位，免得连查两次
            StoreClient insp;
            Patch_CreateInspectionClient.Suppress = true;
            try { insp = StoreClientList.CreateInspectionClient(0, false); }
            finally { Patch_CreateInspectionClient.Suppress = false; }
            try
            {
                insp.displayName = LocHelper.GetLocalizedClientName("name_lun");
                insp.spriteName = "officer_lun";
                insp.bubbleColor = "sec";
                insp.mainDialogue.SetText("CLIENT", Tx.T("lunr_rep_insp_1"));
                if (insp.mainDialogue.nextDialogue != null) insp.mainDialogue.nextDialogue.SetText("CLIENT", Tx.T("lunr_rep_insp_2"));
            }
            catch { }
            Data.I("strict_day", Today, true);

            StoreClient c = NewLun(RVCUT, 5);
            c.dismissable = false;
            LeaveAfter(Chain(c.mainDialogue, c.displayName, K("lunr_rep_after", "lunr_rep_3")), delegate
            {
                if (Data.Stage == "r_trust") Data.Stage = "end";
                LunSirMod.Log("redeem: reported Serpico, Lun cut ties after strict inspection");
            });
            Done(c);
            if (now) { mgr.AddNextClient(c); mgr.AddNextClient(insp); }
            else { mgr.AddClient(insp); mgr.AddClient(c); }
            LunSirMod.Log("day " + Today + ": Lun's strict inspection queued (reported Serpico)");
        }

        // ---- ⑰ 升职：听玩家的建议 ----
        static StoreClient RPromoVisit()
        {
            StoreClient c = NewLun(RVPRO, 5);
            c.dismissable = false;
            string n = c.displayName;
            Dialogue last = Chain(c.mainDialogue, n, K("lunr_pro_1", "lunr_pro_2", "lunr_pro_3", "lunr_pro_4", "lunr_pro_5"));
            Dialogue a = Player(Tx.T("lunr_choice_a"));
            LeaveAfter(Chain(a.NextDialogue(), n, K("lunr_pro_a_1", "lunr_pro_a_2", "lunr_pro_a_3", "lunr_pro_save", "lunr_pro_bye")), null);
            AddChoice(last, a, delegate { RChoose("ra"); }, null);
            Dialogue b = Player(Tx.T("lunr_choice_b"));
            LeaveAfter(Chain(b.NextDialogue(), n, K("lunr_pro_b_1", "lunr_pro_b_2", "lunr_pro_b_3", "lunr_pro_save", "lunr_pro_bye")), null);
            AddChoice(last, b, delegate { RChoose("rb"); }, null);
            return Done(c);
        }

        static void RChoose(string st)
        {
            if (Data.Stage != "r_witness") return;
            Data.Stage = st;
            Data.B("r_saved", false);
            int d = Today + 1;
            while (!IsWednesday(d)) d++;
            Data.I("r_next", d, true);
            LunSirMod.Log("redeem promotion: " + st + ", first weekly visit day " + d);
        }

        // A：每两周销案（证据减半，同原作王尔德善后人的算法）；B：每周罚没物资五折
        static StoreClient RWeeklyVisit()
        {
            bool a = Data.Stage == "ra";
            Data.I("r_next", Today + (a ? 14 : 7), true);
            if (a)
            {
                StoreClient c = NewLun(RVWA, 5);
                bool any = false;
                try { foreach (int v in PlayerStore.Instance.secData.crimeAmount) if (v > 0) any = true; } catch { }
                Dialogue d = any ? Chain(c.mainDialogue, c.displayName, K("lunr_wa_1", "lunr_wa_2", "lunr_pro_bye"))
                                 : Chain(c.mainDialogue, c.displayName, K("lunr_wa_1", "lunr_wa_clean", "lunr_pro_bye"));
                if (any) d.SetEndAction(delegate { HalveEvidence(); });
                return Done(c);
            }
            else
            {
                StoreClient c = NewLun(RVWB, 2);
                c.SetWholesale(50);
                Chain(c.mainDialogue, c.displayName, K("lunr_wb_1", "lunr_wb_2")).SetEndAction(delegate { PutSeizedGoods(); });
                c.acceptDealDialogue = NewChain(c.displayName, Tx.T("lunr_wb_accept"));
                return Done(c);
            }
        }

        static void HalveEvidence()
        {
            try
            {
                List<int> l = PlayerStore.Instance.secData.crimeAmount;
                for (int i = 0; i < l.Count; i++) { int v = l[i]; l[i] = v > 0 ? v - v / 2 - (v % 2) : 0; }
                LunSirMod.Log("evidence halved");
            }
            catch (Exception e) { LunSirMod.LogError("halve evidence failed: " + e); }
        }

        static readonly string[] SeizedIds = { "skincare_cream", "neuroactive_perfume", "pheromone_perfume", "bottled_water_premium",
                                               "black_injector", "large_purple_injector", "blue_blood_bag", "caviar",
                                               "beis_icecream", "packet_red_cigarette", "red_beer", "liquid_luck" };
        static void PutSeizedGoods()
        {
            PlayerStore p = PlayerStore.Instance;
            System.Random r = new System.Random();
            int n = r.Next(5, 9);
            for (int i = 0; i < n; i++)
            {
                try { p.AddDirectSellingItemToTable(SeizedIds[r.Next(SeizedIds.Length)], false, false, false, 0); }
                catch (Exception e) { LunSirMod.LogError("seized item failed: " + e); }
            }
        }

        // ---- 保命一次：拦下 ExecuteGameOver("arrest") ----
        public static bool RTrySave()
        {
            if (!Data.Ready) return false;
            string st = Data.Stage;
            if ((st != "ra" && st != "rb") || Data.B("r_saved")) return false;
            Data.B("r_saved", true);
            Data.I("r_save_day", Today + 1, true);
            try { PlayerStore.Instance.secData.ResetCrime(); } catch { }
            try { PlayerStore.Instance.AddNightLog(Tx.T("lunr_save_log"), "5c8fd6"); } catch { }
            LunSirMod.Log("arrest prevented by Lun (once)");
            return true;
        }

        static StoreClient RSaveVisit()
        {
            if (Data.I("r_save_day", 0) != Today || !Data.B("r_saved")) return null;
            bool a = Data.Stage == "ra";
            StoreClient c = NewLun(RVSAVE, 5);
            Chain(c.mainDialogue, c.displayName, Tx.T("lunr_save_1"), Tx.T("lunr_save_2"), Tx.T(a ? "lunr_save_a" : "lunr_save_b"), Tx.T("lunr_save_3"));
            return Done(c);
        }

        // ---------------- ⑨ 失败后每周三盗卖物资 ----------------
        static StoreClient SaleVisit()
        {
            int week = Data.I("sale_week", 0) + 1;
            Data.I("sale_week", week, true);
            StoreClient c = NewLun(VSALE, 2);
            c.SetWholesale(week <= 4 ? 50 : 33);
            c.SetWanted(100, "", true);
            c.reputationPenalty = 0;
            c.arrestable = true;
            string n = c.displayName;
            Dialogue last;
            if (week <= 4) last = Chain(c.mainDialogue, n, K("lunp_sale_1", "lunp_sale_2", "lunp_sale_3", "lunp_sale_4"));
            else if (week == 5) last = Chain(c.mainDialogue, n, K("lunp_sale5_1", "lunp_sale5_2", "lunp_sale5_3"));
            else last = Chain(c.mainDialogue, n, K("lunp_sale6_1"));
            last.SetEndAction(delegate { PutSaleGoods(); });
            c.acceptDealDialogue = NewChain(n, Tx.T("lunp_sale_accept"));

            Dialogue d = new Dialogue();
            c.customOnArrestDialogue = d;
            d = Chain(d, "CLIENT", Tx.T("lunp_sale_arrest_client_1")).NextDialogue();
            d = Chain(d, "SEC", K("lunp_sale_arrest_sec_1", "lunp_sale_arrest_sec_2", "lunp_sale_arrest_sec_3"));
            d.SetEndAction(delegate
            {
                Data.Stage = "end";
                LunSirMod.Log("reported during sale: storyline ended");
                try { StoreUIManager.Instance.OnArrestDialoguePlayed(); } catch { }
            });
            c.CompleteClientCreation(false);
            return c;
        }

        static void PutSaleGoods()
        {
            PlayerStore p = PlayerStore.Instance;
            System.Random r = new System.Random();
            // 原作第 20 天“盈余物资”
            p.AddDirectSellingItemToTable(PreBuiltItemHelper.CreatePoliceHandgun((ItemFeatureList.EquipmentCondition)2), false, false, false, 0);
            p.AddDirectSellingItemToTable("flashbang_grenade", false, false, false, 0);
            p.AddDirectSellingItemToTable("heavy_pistol_ammo_p", false, false, false, 0);
            p.AddDirectSellingItemToTable("tazer", false, false, false, 0);
            // 詹姆斯·贝利那批治安部货，各 50%
            if (r.Next(2) == 0) p.AddDirectSellingItemToTable("stun_baton", false, false, false, 0);
            if (r.Next(2) == 0) p.AddDirectSellingItemToTable("sec_keycard", false, false, false, 0);
            if (r.Next(2) == 0) p.AddDirectSellingItemToTable("stun_gun", false, false, false, 0);
            if (r.Next(2) == 0) p.AddDirectSellingItemToTable(r.Next(2) == 0 ? PreBuiltItemHelper.LootCrateEvidence() : PreBuiltItemHelper.LootCrateSecurity(), false, false, false, 0);
            int ammo = r.Next(3, 7);
            for (int i = 0; i < ammo; i++) p.AddDirectSellingItemToTable("heavy_pistol_ammo", false, false, false, 0);
        }
    }

    // ---------------- 保护：卖麻醉品不记“贩毒”，盘查查不出（赃物照算） ----------------
    [HarmonyPatch(typeof(SecData), "CheckSoldContraband")]
    static class Patch_CheckSoldContraband
    {
        [ThreadStatic] public static bool SkipDrug;
        static void Prefix(GameItem __0)
        {
            SkipDrug = false;
            try { SkipDrug = Data.Protect && __0 != null && __0.IsGameItemType("NARCOTIC"); } catch { }
        }
        static void Postfix() { SkipDrug = false; }
    }

    [HarmonyPatch(typeof(SecData), "CommitCrime")]
    static class Patch_CommitCrime
    {
        static bool Prefix(string __0)
        {
            return !(Patch_CheckSoldContraband.SkipDrug && __0 == "DRUG_TRAFFICKING");
        }
    }

    [HarmonyPatch(typeof(ContrabandHelper), "InspectItem")]
    static class Patch_InspectItem
    {
        static void Postfix(GameItem __0, ref bool __result)
        {
            try
            {
                if (!__result)
                {
                    // 伦Sir的严格盘查：暗格里的、上锁箱子里的也查出来
                    if (__0 != null && Patch_CreateInspectionClient.IsStrict()) __result = Patch_CreateInspectionClient.StrictInspect(__0);
                    return;
                }
                if (Patch_CreateInspectionClient.IsCurrent()) { __result = false; return; }   // 真正的关照
                if (Data.Protect && __0 != null && __0.IsGameItemType("NARCOTIC") && !__0.IsTag("STOLEN_TAG"))
                    __result = false;
            }
            catch { }
        }
    }

    // 升职成功、保护有效且还没有治安部 VIP 特权时，例行盘查有 30% 概率换成“伦长官派来的盘查员”：什么都查不出来
    [HarmonyPatch(typeof(StoreClientList), "CreateInspectionClient")]
    static class Patch_CreateInspectionClient
    {
        public const int Chance = 30;
        public static bool Suppress;
        static void Postfix(bool __1, ref StoreClient __result)
        {
            try
            {
                if (Suppress || __1 || __result == null || !Data.Protect) return;
                if (StoreReputation.IsPerkUnlocked("SEC_VIP")) return;
                if (new System.Random().Next(100) >= Chance) return;
                Data.I("care_day", StoreStation.Instance.dayCounter, true);   // 不改 identifier（原作用它去重），按“今天”记
                __result.mainDialogue.SetText("CLIENT", Tx.T("lunp_care_1"));
                if (__result.mainDialogue.nextDialogue != null) __result.mainDialogue.nextDialogue.SetText("CLIENT", Tx.T("lunp_care_2"));
                LunSirMod.Log("inspection: Lun's inspector this time");
            }
            catch (Exception e) { LunSirMod.LogError("inspector patch failed: " + e); }
        }

        public static bool IsStrict()
        {
            try
            {
                StoreClientInstance ci = PlayerStore.Instance.currentClientInstance;
                if (ci == null || ci.GetClientBlueprint() == null || ci.GetClientBlueprint().identifier != "securityInspector") return false;
                return Data.Ready && Data.I("strict_day", -1) == StoreStation.Instance.dayCounter;
            }
            catch { return false; }
        }

        // 同原作 InspectItem，但不跳过暗格（ITEM_HIDDEN_TAG）、上锁（ITEM_BEHIND_LOCK_TAG / LOCKED_TAG）的物品
        public static bool StrictInspect(GameItem it)
        {
            bool stolen = it.IsTag("STOLEN_TAG");
            if (!it.IsTag("CONTRABAND_ITEM_TAG") && !stolen) return false;
            string lvl = null;
            try { TagState s = it.GetTagReadonly("CONTRABAND_LEVEL"); if (s != null) lvl = s.GetString(); } catch { }
            if (lvl == "CONTRABAND_LEVEL_NONE" && !stolen) return false;
            return true;
        }

        public static bool IsCurrent()
        {
            try
            {
                StoreClientInstance ci = PlayerStore.Instance.currentClientInstance;
                if (ci == null || ci.GetClientBlueprint() == null || ci.GetClientBlueprint().identifier != "securityInspector") return false;
                return Data.Ready && Data.I("care_day", -1) == StoreStation.Instance.dayCounter;
            }
            catch { return false; }
        }
    }

    // 救赎线：线人期间举报通缉犯 → 办案记录 +1
    [HarmonyPatch(typeof(PlayerStore), "GrantWantedCaptureReward")]
    static class Patch_GrantWantedCaptureReward
    {
        static void Postfix()
        {
            try
            {
                if (!Story.RCounting) return;
                Data.I("r_wanted", Data.I("r_wanted", 0) + 1, true);
                Story.RAward();
            }
            catch (Exception e) { LunSirMod.LogError("wanted count failed: " + e); }
        }
    }

    // 救赎线升职后：A「值得信赖」、B「可靠供应商」不看声望直接生效
    [HarmonyPatch(typeof(StoreReputation), "IsPerkUnlocked")]
    static class Patch_IsPerkUnlocked
    {
        static void Postfix(string __0, ref bool __result)
        {
            if (__result || __0 == null) return;
            if (__0 != "SEC_TRUSTED" && __0 != "SEC_RELIABLE_VENDOR") return;
            try
            {
                if (!Data.Ready) return;
                string st = Data.Stage;
                if ((__0 == "SEC_TRUSTED" && st == "ra") || (__0 == "SEC_RELIABLE_VENDOR" && st == "rb")) __result = true;
            }
            catch { }
        }
    }

    // 救赎线·革命军内线：伦Sir提前透露治安部的行动（同原作「值得信赖」对治安部行动的效果）
    [HarmonyPatch(typeof(StoreOperationManager), "CanPlayerKnowFactionOperation")]
    static class Patch_CanPlayerKnowFactionOperation
    {
        static void Postfix(string __0, ref bool __result)
        {
            if (__result || __0 != "FACTION_SECURITY") return;
            try { if (Data.Ready && Data.Stage == "rr") __result = true; } catch { }
        }
    }

    // 救赎线升职后：被捕时伦Sir保你一次
    [HarmonyPatch(typeof(PlayerStore), "ExecuteGameOver")]
    static class Patch_ExecuteGameOver
    {
        static bool Prefix(string __0)
        {
            try
            {
                if (__0 != "arrest" || !Story.RTrySave()) return true;
                // 盘查员的两处调用之后会自己 DismissCurrentClient；其他（如 Graft 逮捕）要我们让来访者离开
                bool inspector = false;
                try
                {
                    StoreClientInstance ci = PlayerStore.Instance.currentClientInstance;
                    inspector = ci != null && ci.GetClientBlueprint() != null && ci.GetClientBlueprint().identifier == "securityInspector";
                }
                catch { }
                if (!inspector) { try { DialogUIManager.Instance.CurrentClientLeave(1f); } catch { } }
                return false;
            }
            catch (Exception e) { LunSirMod.LogError("arrest save failed: " + e); return true; }
        }
    }

    // 乔治奥替玩家给塞尔皮科送食物（第 52 天伦Sir的台词用）
    [HarmonyPatch(typeof(SerpicoStoryline), "DeliverGeorgioFood")]
    static class Patch_DeliverGeorgioFood
    {
        static void Prefix()
        {
            try { if (Data.Ready && !SerpicoStoryline.IsFed()) Data.B("sp_georgio", true); } catch { }
        }
    }

    // 伦Sir的严格盘查：走私者暗格、隐藏容器不再挡住搜查
    [HarmonyPatch(typeof(ContrabandHelper), "IsBlockSearchContainer")]
    static class Patch_IsBlockSearchContainer
    {
        static bool Prefix(ref bool __result)
        {
            if (!Patch_CreateInspectionClient.IsStrict()) return true;
            __result = false;
            return false;
        }
    }

    // 委托板「退休烧烤派对」完成 → 升职判定 +1 点
    [HarmonyPatch(typeof(StoreRequest), "DispenseReward")]
    static class Patch_DispenseReward
    {
        static void Postfix(StoreRequest __instance)
        {
            try
            {
                if (__instance != null && __instance.id == "unique_lun_retirement" && Data.Ready)
                {
                    Data.B("bbq", true);
                    LunSirMod.Log("retirement BBQ request completed");
                }
            }
            catch { }
        }
    }
}
