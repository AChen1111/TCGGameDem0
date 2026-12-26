namespace AChen.Configuration
{
    /// <summary>保存本次启动选定的内容版本，供配置加载与后端请求使用同一份发布信息。</summary>
    public static class ContentSession
    {
        /// <summary>从主包启动上下文绑定发布信息，并清除上一轮启动的重启要求。</summary>
        public static void Bind(StartupContext context)
        {
            if (context == null) throw new System.ArgumentNullException(nameof(context));
            BackendUrl = context.BackendUrl; Target = context.Target;
            ConfigHash = context.ConfigHash; Channel = context.Channel;
            Platform = context.Platform; AppVersion = context.AppVersion;
            ReleaseId = context.ReleaseId; Configs = context.Configs;
            CatalogUrl = context.CatalogUrl; ServerTime = context.ServerTime;
            ServerTimeReceivedAt = context.ServerTimeReceivedAt;
            UseLocalAssets = context.UseLocalAssets; RestartRequired = false;
        }
        public static string BackendUrl;
        public static string Target;
        public static string ConfigHash;
        public static string Channel;
        public static string Platform;
        public static string AppVersion;
        public static string ReleaseId;
        public static ConfigArtifact[] Configs;
        public static string CatalogUrl;
        public static System.DateTimeOffset ServerTime;
        public static System.DateTimeOffset ServerTimeReceivedAt;
        // 后端发现运行内容与当前发布不兼容时置位，活动领取等入口据此停止使用旧内容。
        public static bool RestartRequired;
        /// <summary>Editor 默认走工程内资源与配置, 不拉远程内容包.</summary>
        public static bool UseLocalAssets;
    }
}
