using UnityEngine;
using UnityEngine.UI;

public class DamagePanel : MonoBehaviour
{
    private Image Image;

    private float alpha;

    private readonly int damageAlpha = 70;

    void Start()
    {
        Image = GetComponent<Image>();
        alpha = 0;
    }


    // Update is called once per frame
    void Update()
    {
        if(alpha > 0)
        {
            alpha -= damageAlpha * Time.deltaTime;
        }

        Image.color = new Color(1, 0, 0, alpha/255);

    }

    public void Damage()
    {
        alpha = damageAlpha;
    }
}
