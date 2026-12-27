using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

/// <summary>
/// 非泛型基类,便于统一收进列表并按顺序初始化
/// </summary>
public abstract class MonoSingleton : MonoBehaviour
{
    public virtual UniTask InitializeAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return UniTask.CompletedTask;
    }
}

/// <summary>
/// MonoBehaviour单例:换场景时随场景销毁
/// </summary>
public abstract class MonoSingleton<T> : MonoSingleton where T : MonoSingleton<T>
{
    private static T s_instance;
    public static bool HasInstance => s_instance != null;
    public static T Instance
    {
        get
        {
            if (s_instance == null)
            {
                throw new InvalidOperationException(typeof(T).Name + " 未在 Init 场景挂载");
            }
            return s_instance;
        }
    }

    protected virtual bool Persistent => false;

    private void Awake()
    {
        if (s_instance != null && s_instance != this)
        {
            Destroy(gameObject);
            return;
        }
        s_instance = (T)this;
        if (Persistent)
        {
            DontDestroyOnLoad(gameObject);
        }
    }

    private void OnDestroy()
    {
        if (s_instance != this)
        {
            return;
        }

        s_instance = null;
        OnRelease();
    }

    protected virtual void OnRelease() { }
}

/// <summary>
/// MonoBehaviour单例:换场景不销毁
/// </summary>
public abstract class PersistentMonoSingleton<T> : MonoSingleton<T> where T : PersistentMonoSingleton<T>
{
    protected override bool Persistent => true;
}
