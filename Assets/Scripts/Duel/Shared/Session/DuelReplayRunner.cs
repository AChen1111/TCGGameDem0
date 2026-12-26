namespace AChen.Duel.Core
{
    public sealed class DuelReplayVerification
    {
        public bool Verified { get; internal set; }
        public int CheckedCommands { get; internal set; }
        public long MismatchSequence { get; internal set; }
        public string Error { get; internal set; } = "";
        public string FinalStateHash { get; internal set; } = "";
    }

    /// <summary>从开局记录重建完整规则状态，逐条重放命令并核对每一步的状态与事件摘要。</summary>
    public static class DuelReplayRunner
    {
        public static DuelReplayVerification Run(DuelCardCatalog catalog, DuelReplayRecord replay)
        {
            var outcome = new DuelReplayVerification();
            var start = replay.Start;
            // 卡牌目录与规则包必须和录制时一致，否则同一命令也可能得到不同结算结果。
            if (start.CatalogHash != catalog.Fingerprint)
            { outcome.Error = "CATALOG_MISMATCH"; return outcome; }
            if (!DuelRulePackage.CreateDefault(catalog).Matches(start))
            { outcome.Error = "RULE_PACKAGE_MISMATCH"; return outcome; }
            // 开局记录携带随机种子、先手与卡组，重新初始化后先确认初始状态完全一致。
            var engine = new DuelEngine(catalog, start);
            outcome.FinalStateHash = DuelStateDigest.Compute(engine.State);
            if (replay.InitialStateHash != outcome.FinalStateHash)
            { outcome.Error = "INITIAL_STATE_MISMATCH"; return outcome; }
            foreach (var entry in replay.Entries)
            {
                var actual = engine.Apply(entry.Command);
                outcome.FinalStateHash = DuelStateDigest.Compute(engine.State);
                // 同时核对命令是否被接受、版本和事件，避免只比最终场面漏掉中途的结算差异。
                if (entry.Sequence != outcome.CheckedCommands + 1L || actual.Accepted != entry.Accepted
                    || actual.Error != entry.Error || actual.Revision != entry.Revision || outcome.FinalStateHash != entry.StateHash
                    || DuelStateDigest.ComputeEvents(actual.Events) != entry.EventsHash)
                {
                    outcome.MismatchSequence = entry.Sequence;
                    outcome.Error = "STEP_MISMATCH";
                    return outcome;
                }
                outcome.CheckedCommands++;
            }
            outcome.Verified = true;
            return outcome;
        }
    }
}
