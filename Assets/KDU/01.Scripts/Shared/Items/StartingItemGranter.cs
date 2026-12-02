using System.Collections.Generic;
using UnityEngine;
using PrototypeRT;

// 시작 시 인벤토리에 지급하는 아이템 (예: 비상 식량)
public class StartingItemGranter : MonoBehaviour
{
    [Tooltip("시작 지급 아이템")]
    [SerializeField] private List<ItemBase> startingItems = new();

    [Tooltip("인벤토리. 비우면 자동 탐색")]
    [SerializeField] private InventoryController inventory;

    // 씬 로드(새 런)마다 시작 층에서 1회 지급. 이어하기는 RunRestorer가 인벤토리를 덮어씀
    private void Start()
    {
        if (RunState.Instance == null || RunState.Instance.CurrentDepth != 1)
            return;

        if (inventory == null)
            inventory = FindFirstObjectByType<InventoryController>();

        if (inventory == null)
            return;

        foreach (ItemBase item in startingItems)
        {
            if (item == null)
                continue;

            inventory.TryAddItem(item.CreateInstance());
        }
    }
}
