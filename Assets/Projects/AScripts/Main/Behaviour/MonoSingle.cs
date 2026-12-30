using UnityEngine;

public class MonoSingle<T> : MonoBehaviour where T : MonoBehaviour
{
    private static T instance;

    public static T Instance
    {
        get
        {
            if (instance != null) return instance;

            T existing = FindFirstObjectByType<T>();
            if (existing != null)
            {
                instance = existing;
                return instance;
            }

            instance = new GameObject(typeof(T).Name).AddComponent<T>();
            return instance;
        }
    }

    public static T ExistingInstance
    {
        get
        {
            if (instance != null) return instance;
            return FindFirstObjectByType<T>();
        }
    }

    protected virtual void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }

        instance = this as T;
        DontDestroyOnLoad(gameObject);
    }

}
