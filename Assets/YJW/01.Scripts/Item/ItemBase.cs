using UnityEngine;

public enum ItemType
{
    Equipment,
    potion,
    Scroll,
    Others,
    Relic
}
public enum EquipmentSlot
{
    None,          // 장착 불가
    Weapon,        // 무기
    Armor,         // 갑옷
    Ring,          // 반지
    Artifact,      // 유물
    Rune           // 룬
}
public class ItemBase : ScriptableObject
{
    [SerializeField] private int id;
    [SerializeField] protected string itemName;
    [SerializeField] protected string description;
    [SerializeField] protected Sprite icon;
    [SerializeField] protected ItemType itemType;
    [SerializeField] protected EquipmentSlot slot;
    [SerializeField] protected int width;
    [SerializeField] protected int height;
    [SerializeField] private bool canEnhance;
    [SerializeField] private bool canCurse;
    [SerializeField] private bool canAnalyze;

    public int Id => id;
    public string Name { get => itemName; set => itemName = value; }
    public string Description { get => description; set => description = value; }
    // 툴팁용 이름/설명은 LocalizationManager의 item_name_<id>/item_desc_<id> 키로 조회한다.
    public string LocalizedName => LocalizationManager.GetOrDefault($"item_name_{id}", itemName);
    public string LocalizedDescription => LocalizationManager.GetOrDefault($"item_desc_{id}", description);
    public Sprite Icon { get => icon; set => icon = value; }
    public ItemType ItemType { get => itemType; set => itemType = value; }
    public EquipmentSlot Slot => slot;
    public int Width { get => width; set => width = value; }
    public int Height { get => height; set => height = value; }
    public bool CanEnhance => canEnhance;
    public bool CanCurse => canCurse;
    public bool CanAnalyze => canAnalyze;

    public virtual void Use() { }
    public virtual void Use(ItemInstance target) { }
    public virtual string GetToolTipStats() {
        return $"[{LocalizedName}]\n" +
               $"--------------------\n" +
               $"{LocalizedDescription}";
    }
	public virtual ItemInstance CreateInstance(){ return new ItemInstance { data = this }; }
}
