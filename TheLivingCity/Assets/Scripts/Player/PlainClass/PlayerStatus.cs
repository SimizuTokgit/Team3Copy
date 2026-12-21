using System;
using UnityEngine;

public class PlayerStatus
{
    // 変更通知用イベント
    public event Action GetMaxSpeedItem;
    public event Action GetAcceleratorPowerItem;
    public event Action GetPerseverancePowerItem;
    public event Action GetBoostPowerItem;
    public event Action GetMagnetPowerItem;
    public event Action GetTurningPowerItem;

    public float MAX_SPEED { get; private set; }              //最高速度
    public float ACCELERATOR_POWER { get; private set; }      //加速力
    public float PERSEVERANCE_POWER { get; private set; }     //忍耐力
    public float BOOST_POWER { get; private set; }            //ブースト力
    public float MAGNET_POWER { get; private set; }           //アイテム回収力
    public float TURNING_POWER { get; private set; }          //小回り力


    public int MAX_SPEED_LIMIT { get; private set; } = 80;

    //清水 ステータスは float なので、アイテムで 0.5 ずつのように細かく上げられる

    //最初の値（清水 上がりにくくする計算にも使う）
    private const float START_MAX_SPEED = 40;
    private const float START_ACCELERATOR = 10;
    private const float START_PERSEVERANCE = 20;
    private const float START_BOOST = 1;
    private const float START_MAGNET = 10;
    private const float START_TURNING = 10;

    //コンストラクタ(初期化関数)
    public PlayerStatus()
    {
        MAX_SPEED = START_MAX_SPEED;
        ACCELERATOR_POWER = START_ACCELERATOR;
        PERSEVERANCE_POWER = START_PERSEVERANCE;
        BOOST_POWER = START_BOOST;
        MAGNET_POWER = START_MAGNET;
        TURNING_POWER = START_TURNING;
    }

    /// <summary>
    /// 清水 上がるほど上がりにくくする
    /// アイテムで上がる量を「今の値が最初の何倍か」で割る（最初の2倍になったら半分、3倍なら3分の1しか上がらない）
    /// </summary>
    private static float Gain(float amount, float now, float start)
    {
        return amount * start / Mathf.Max(now, start);
    }

    //清水 ステータスはどれも上限なしで上がり続ける（ただし上がるほど上がりにくい）
    //最高速度は走っているときの速さ（ここまで加速する）と、ブースト後に戻る速さを決める
    //MAX_SPEED_LIMIT はスピードメーターの目盛り（1周分）として使う
    public void MaxSpeedUpGrade(float speed)
    {
        MAX_SPEED += Gain(speed, MAX_SPEED, START_MAX_SPEED);

        GetMaxSpeedItem?.Invoke();   // ← 変化を通知
    }

    public void AcceleratorUpGrade(float accel)
    {
        ACCELERATOR_POWER += Gain(accel, ACCELERATOR_POWER, START_ACCELERATOR);

        GetAcceleratorPowerItem?.Invoke();
    }

    public void PerseveranceUpGrade(float perseverance)
    {
        PERSEVERANCE_POWER += Gain(perseverance, PERSEVERANCE_POWER, START_PERSEVERANCE);

        GetPerseverancePowerItem?.Invoke();
    }

    public void BoostUpGrade(float boost)
    {
        BOOST_POWER += Gain(boost, BOOST_POWER, START_BOOST);

        GetBoostPowerItem?.Invoke();
    }

    public void MagnetUpGrade(float magnet)
    {
        MAGNET_POWER += Gain(magnet, MAGNET_POWER, START_MAGNET);

        GetMagnetPowerItem?.Invoke();
    }

    public void TurningUpGrade(float turning)
    {
        TURNING_POWER += Gain(turning, TURNING_POWER, START_TURNING);

        GetTurningPowerItem?.Invoke();
    }

    public int GetMaxSpeedLimit()
    {
        return MAX_SPEED_LIMIT;
    }
}
