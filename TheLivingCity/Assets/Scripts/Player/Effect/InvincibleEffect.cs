using UnityEngine;

public class InvincibleEffect : MonoBehaviour
{
    private float invincibleTime;

    private ParticleSystem invincibleEffect;

    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        invincibleEffect = GetComponent<ParticleSystem>();
        invincibleEffect.Stop();
        invincibleTime = 0;
    }

    public void SetInvincibleEffect(float time)
    {
        invincibleEffect.Play();
        invincibleTime = time;
    }

    private void Update()
    {
        if( invincibleTime <= 0 )
        {
            invincibleEffect.Stop(true);
            invincibleTime = 0;
        }
        else
        {
            invincibleTime -= Time.deltaTime;
        }
    }
}
