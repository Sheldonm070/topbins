using System.Collections;
using UnityEngine;

// The front row of real 3D fans behind the goal (built by SpotKick > Build Game Scene).
// They idle out of step with each other and jump up or hold their heads when something happens.
public class Fans : MonoBehaviour
{
    public static Fans Instance;

    public Animator[] fans;
    public string idleState = "Idle";
    public string[] cheerStates = { "Celebrate" };
    public string[] sadStates = { "Disappointed" };

    void Awake() { Instance = this; }
    void OnDestroy() { if (Instance == this) Instance = null; }

    void Start()
    {
        if (fans == null) return;
        foreach (Animator a in fans)
        {
            if (a == null) continue;
            a.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
            a.speed = Random.Range(0.85f, 1.15f);
            a.Play(idleState, 0, Random.value);   // out of step, so they don't move like robots
        }
    }

    public void React(bool happy)
    {
        if (fans == null || !isActiveAndEnabled) return;
        StopAllCoroutines();
        StartCoroutine(ReactRoutine(happy));
    }

    IEnumerator ReactRoutine(bool happy)
    {
        string[] pool = happy ? cheerStates : sadStates;
        if (pool == null || pool.Length == 0) yield break;
        // a ripple: fans nearest the middle react first
        float[] delay = new float[fans.Length];
        for (int i = 0; i < fans.Length; i++)
            delay[i] = fans[i] == null ? 99f : Mathf.Abs(fans[i].transform.position.x) * 0.03f + Random.Range(0f, 0.25f);
        float t = 0f;
        bool[] done = new bool[fans.Length];
        int left = fans.Length;
        while (left > 0 && t < 2f)
        {
            t += Time.deltaTime;
            for (int i = 0; i < fans.Length; i++)
            {
                if (done[i] || t < delay[i]) continue;
                done[i] = true;
                left--;
                if (fans[i] == null) continue;
                fans[i].speed = Random.Range(0.9f, 1.15f);
                fans[i].CrossFadeInFixedTime(pool[Random.Range(0, pool.Length)], 0.25f);
            }
            yield return null;
        }
    }
}
