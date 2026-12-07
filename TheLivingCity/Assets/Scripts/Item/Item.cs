using UnityEngine;

//安井
//強化アイテム
public abstract class Item : MonoBehaviour
{
    [SerializeField] protected float UP_NUMBER; //どれだけ上げるか（0.5 のような小数も使える）
    [SerializeField] public ParticleSystem ItemEffect;
    [SerializeField] public AudioClip ItemSE;

    public abstract void UpGrade(PlayerStatus playerStatus);

    //柴田　取った時の画面に出すImage
    public GameObject PopupImage;
}
