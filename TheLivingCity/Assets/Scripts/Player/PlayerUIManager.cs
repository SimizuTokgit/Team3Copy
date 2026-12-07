using UnityEngine;

public class PlayerUIManager : MonoBehaviour
{
    private MaterImageManager materImageManager;
    private MaterTextManager materTextManager;

    private HPBerManager hpBarManager;

    private DamagePanel damagePanel;

    public void Init(int HP)
    {
        materImageManager = FindFirstObjectByType<MaterImageManager>();
        materTextManager = FindFirstObjectByType<MaterTextManager>();
        hpBarManager = FindFirstObjectByType<HPBerManager>();
        hpBarManager.Init(HP);

        damagePanel = FindFirstObjectByType<DamagePanel>();
    }

    public void Damage(int hp)
    {
        hpBarManager.CalculationFillAmount(hp);
        damagePanel.Damage();
    }

    public void HealHP(int hp)
    {
        hpBarManager.CalculationFillAmount(hp);
    }
}
