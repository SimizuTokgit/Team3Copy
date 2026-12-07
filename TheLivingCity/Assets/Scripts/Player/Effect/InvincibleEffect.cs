using UnityEngine;

public class InvincibleEffect : MonoBehaviour
{
    private float invincibleTime;

    private ParticleSystem particleSystem;

    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        particleSystem = GetComponent<ParticleSystem>();
        particleSystem.Stop();
        invincibleTime = 0;
    }

    public void SetInvincibleEffect(float time)
    {
        particleSystem.Play();
        invincibleTime = time;
    }

    private void Update()
    {
        if( invincibleTime <= 0 )
        {
            particleSystem.Stop(true);
            invincibleTime = 0;
        }
        else
        {
            invincibleTime -= Time.deltaTime;
        }
    }
}
