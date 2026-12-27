using System;

namespace AChen.Duel.Core
{
    /// <summary>一张卡的共享规则。效果、召唤手续与限制使用稳定编号。</summary>
    [Serializable]
    public sealed class AtomFile
    {
        public SummonProcedure[] procedures = Array.Empty<SummonProcedure>();
        public AtomProgram[] programs = Array.Empty<AtomProgram>();
        public SummonPolicy policy = new SummonPolicy();
    }

    /// <summary>与工具和导出器共享的纯数据，一个程序只产生一条能力（一个链节）或一条永续规则。</summary>
    [Serializable]
    public sealed class AtomProgram
    {
        public string Id = "";
        public string Kind = "Activated";
        public string Trigger = "";
        public string UsageKey = "";
        public int Speed = 1;
        public int Limit;
        public bool RefundOnNegate;
        public bool Mandatory;
        public bool OptionalWhen;
        public bool DamageStep;
        public string[] Zones = Array.Empty<string>();
        public AtomNode[] Conditions = Array.Empty<AtomNode>();
        public AtomNode[] Costs = Array.Empty<AtomNode>();
        public AtomNode[] Targets = Array.Empty<AtomNode>();
        public AtomNode[] Actions = Array.Empty<AtomNode>();
    }

    /// <summary>Filter 中的分号表示同时满足。ValueFrom 为动态基数，Value 为倍率或常量。</summary>
    [Serializable]
    public sealed class AtomNode
    {
        public string Op = "";
        public string Program = "";
        public string Subject = "";
        public string Filter = "";
        public string Condition = "";
        public string ValueFrom = "";
        public string Duration = "";
        public string Prompt = "";
        public int Value;
    }
}
