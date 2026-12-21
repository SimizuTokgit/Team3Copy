using UnityEngine;

public class CineCameraController : MonoBehaviour
{
    [SerializeField] private GameObject[] CineCamera;
    [SerializeField] private MotherComputer MotherComputer;

    private void Start()
    {
        MotherComputer = FindAnyObjectByType<MotherComputer>();
        if (MotherComputer) SetTarget(MotherComputer.transform);
    }

    //清水 ボスが何体も出るので、出てきたボスに合わせてカメラを置き直せるようにした
    public void SetTarget(Transform boss)
    {
        // 渡されたボスの名前を取得
        string bossName = boss.name.Replace("(Clone)", "");
        if (bossName == "MotherComputer")
        {
            CineCamera[0].transform.position = new Vector3(-25f, 45f, boss.position.z - 120f);
            CineCamera[1].transform.position = new Vector3(45f, 45f, boss.position.z - 120f);
            CineCamera[2].transform.position = new Vector3(20f, 20, boss.position.z - 50f);
            CineCamera[3].transform.position = new Vector3(20f, 20, boss.position.z - 150f);
        }
        else if(bossName == "MotherComputerMini")
        {
            CineCamera[0].transform.position = new Vector3(22f, 21f, boss.position.z - 8f);
            CineCamera[1].transform.position = new Vector3(27f, 21f, boss.position.z - 8f);
            CineCamera[2].transform.position = new Vector3(24f, 22f, boss.position.z - 5f);
            CineCamera[3].transform.position = new Vector3(24f, 20f, boss.position.z - 10f);
        }
    }
}
