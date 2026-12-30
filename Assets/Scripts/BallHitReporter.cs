using UnityEngine;

// Sits on the ball and tells PenaltyGame what the ball touched (posts, crossbar, etc).
public class BallHitReporter : MonoBehaviour
{
    public System.Action<Collision> OnHit;

    void OnCollisionEnter(Collision collision)
    {
        if (OnHit != null) OnHit(collision);
    }
}
