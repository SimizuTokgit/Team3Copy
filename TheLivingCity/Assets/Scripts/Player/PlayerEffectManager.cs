using UnityEngine;

public class PlayerEffectManager : MonoBehaviour
{
    [SerializeField] private GameObject JustLandingEffect;

    [SerializeField] private ParticleSystem BoostEffect;

    private InvincibleEffect invincibleEffect;

    private void Start()
    {
        invincibleEffect = FindFirstObjectByType<InvincibleEffect>();
    }

    public void JustLanding()
    {
        var LandingEffect = Instantiate(JustLandingEffect,this.transform);
        Destroy(LandingEffect,1);
    }

    public void PlayBoostEffect()
    {
        BoostEffect.Play();
    }

    public void PlayInvincibleEffect(float time)
    {
        invincibleEffect.SetInvincibleEffect(time);
    }
}
