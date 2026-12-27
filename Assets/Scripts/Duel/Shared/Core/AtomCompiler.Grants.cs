using System;
using System.Linq;

namespace AChen.Duel.Core
{
    public static partial class AtomCompiler
    {
        // 编排程序是目录快照中的私有副本。保留原始限次组，唯一运行时编号只区分赋予记录。
        internal static IAbilityHandler BindGrant(string hostId, string runtimeId, AtomProgram program)
        {
            var zones = ValidateHeader(program.Id.Substring(0, program.Id.IndexOf('.')), program);
            if (program.Limit > 0 && program.UsageKey.Length == 0) program.UsageKey = program.Id;
            program.Id = runtimeId;
            return CompileBoundAbility(hostId, program, zones);
        }

        static AtomStep CompileGrantAction(AtomNode node)
        {
            string op = node.Op;
            string program = node.Program;
            if (program.IndexOf('.') <= 0) throw new FormatException(op + " 需指定完整的原子程序编号");
            if (node.Subject != "Source" && node.Subject != "Selected" && node.Subject != "Target")
                throw new FormatException(op + " 只支持 Source、Target 或 Selected");
            var targets = ResolveTargets(node);
            if (op == "RemoveEffect")
            {
                if (node.Duration.Length != 0) throw new FormatException("移除能力不指定期限");
                return new AtomStep { Execute = (c, link) =>
                {
                    foreach (var target in targets(c, link).Where(c.IsAffected).ToArray())
                        c.Engine.RevokePrograms(c.SourceRef, target.Ref, program);
                    return true;
                }};
            }
            Func<EffectContext, int> expiry = node.Duration switch
            {
                "Turn" => c => c.State.Turn,
                "NextTurn" => c => c.State.Turn + 1,
                "UntilLeaves" => c => 0,
                "WhileSourcePresent" => c => 0,
                _ => throw new FormatException(op + " 需要明确的赋予期限")
            };
            bool requiresSource = node.Duration == "WhileSourcePresent";
            return new AtomStep { Execute = (c, link) =>
            {
                foreach (var target in targets(c, link).Where(c.IsAffected).ToArray())
                {
                    if (op == "CopyEffect") c.CopyEffect(target, program, expiry(c), requiresSource);
                    else c.GrantEffect(target, program, expiry(c), requiresSource);
                }
                return true;
            }};
        }
    }
}
