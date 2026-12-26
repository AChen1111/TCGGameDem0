using System.Text.RegularExpressions;
using System.Threading;
using AChen.Networking;
using Cysharp.Threading.Tasks;

namespace AChen.Player
{
    public enum AuthMode
    {
        Login,
        Register
    }

    public readonly struct AuthResult
    {
        public bool Succeeded { get; }
        public LocalizedMessage ErrorMessage { get; }

        AuthResult(bool succeeded, LocalizedMessage errorMessage)
        {
            Succeeded = succeeded;
            ErrorMessage = errorMessage;
        }

        public static AuthResult Success() => new AuthResult(true, null);
        public static AuthResult Failure(LocalizedMessage message) => new AuthResult(false, message);
    }

    /// <summary>
    /// 登录/注册流程：输入校验、调用会话、错误码转用户提示。不含任何 UI 表现。
    /// </summary>
    public static class AuthFlow
    {
        static readonly Regex s_usernamePattern = new Regex(@"^[A-Za-z0-9_]{3,24}$", RegexOptions.Compiled);

        /// <summary>返回 null 表示通过，否则为多语言 key。</summary>
        public static string Validate(AuthMode mode, string username, string password, string passwordConfirm)
        {
            if (username == null || !s_usernamePattern.IsMatch(username))
            {
                return "err.username_invalid";
            }

            if (password == null || password.Length is < 8 or > 128)
            {
                return "err.password_length";
            }

            // 密码强度与二次确认只约束注册；登录时仍允许提交已有账号的密码。
            if (mode == AuthMode.Register && IsWeakPassword(password))
            {
                return "err.password_weak";
            }

            if (mode == AuthMode.Register && password != passwordConfirm)
            {
                return "err.password_mismatch";
            }

            return null;
        }

        /// <summary>密码至少同时包含字母与非字母字符.</summary>
        static bool IsWeakPassword(string value)
        {
            bool hasLetter = false;
            bool hasNumberOrSymbol = false;
            foreach (char character in value)
            {
                if (char.IsLetter(character)) hasLetter = true;
                else hasNumberOrSymbol = true;
            }

            return !hasLetter || !hasNumberOrSymbol;
        }

        /// <summary>调用 PlayerSession 完成登录或注册。取消时抛出 OperationCanceledException，其余后端错误转为失败结果。</summary>
        public static async UniTask<AuthResult> AuthenticateAsync(
            AuthMode mode,
            string username,
            string password,
            CancellationToken cancellationToken)
        {
            try
            {
                // 会话建立、资料更新和登录事件统一由 PlayerSession 完成，此处只返回流程结果。
                if (mode == AuthMode.Register)
                {
                    await PlayerSession.Instance.RegisterAsync(username, password, cancellationToken);
                    ALog.Log("账号注册成功并建立玩家会话.", ALogCategories.Net);
                }
                else
                {
                    await PlayerSession.Instance.LoginAsync(username, password, cancellationToken);
                    ALog.Log("账号登录成功并建立玩家会话.", ALogCategories.Net);
                }

                return AuthResult.Success();
            }
            // 只把后端业务错误转为提示；取消异常继续交给调用方结束当前流程。
            catch (BackendApiException exception)
            {
                ALog.LogError(
                    $"账号认证失败. Mode={mode}; Code={exception.Code}; Status={exception.StatusCode}",
                    ALogCategories.Net);
                return AuthResult.Failure(exception.UserMessage);
            }
        }
    }
}
