using UnityEngine;
//柴田
//プレイヤーのコライダーが関係する部分のクラス
public class PlayerCollider : MonoBehaviour
{
    private Player _player;
    private DamageScreen _damageScreen;

    //清水 ガスバーナーと電撃は一撃死ではなく、速さに関係なくこれだけ HP が減る（HP は最大100）
    [Header("ガスバーナー・電撃のダメージ")]
    [SerializeField] private int BurnerDamage = 40;
    [SerializeField] private int ShockDamage = 40;
    private void Start()
    {
        _player = GetComponent<Player>();
        _damageScreen = FindAnyObjectByType<DamageScreen>();
    }

    private void OnTriggerEnter(Collider other)
    {

        if (other.gameObject.layer == LayerMask.NameToLayer("Obstacle"))
        {
            if (!_player.isInvincible)  //無敵かどうか
            {
                _damageScreen.Damage();

                //清水 障害物ごとの HP の減り（木・看板など細い物は小さい）
                ObstacleInfo info = other.GetComponentInParent<ObstacleInfo>();
                _player.Damage(info ? info.GetDamageRate() : 1f);

                if (_player.tutorialManager != null)
                {
                    if (_player.tutorialManager.IsStep(TutorialManager.StepKind.Dodge))
                    {
                        _player.tutorialManager.DodgeTimeReset();
                    }
                }

            }
        }

        //一撃死亡オブジェクトに当たった時の処理
        else if(other.gameObject.layer == LayerMask.NameToLayer("Dead"))
        {
            if (!_player.isInvincible)  //無敵かどうか
            {
                _damageScreen.Damage();

                //清水 何にやられたかで、ゲームオーバーの演出を変える
                GameOverCause.Cause cause = GameOverCause.FromHazard(other);

                if (cause == GameOverCause.Cause.Burner || cause == GameOverCause.Cause.Shock)
                {
                    //清水 ガスバーナー・電撃は大ダメージだけ。HP が 0 になったときだけ、その演出のゲームオーバーにする
                    _player.FixedDamage(cause == GameOverCause.Cause.Burner ? BurnerDamage : ShockDamage);
                    if (_player.HP <= 0) GameOverCause.Set(cause);
                }
                else
                {
                    //プレス機・電車などは今までどおり一撃死
                    GameOverCause.Set(cause);
                    _player.DeadDamage();
                }

                if (_player.tutorialManager != null)
                {
                    if (_player.tutorialManager.IsStep(TutorialManager.StepKind.Dodge))
                    {
                        _player.tutorialManager.DodgeTimeReset();
                    }
                }

            }
        }
    }
}
