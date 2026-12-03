using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 큰 오브젝트(보스 등)와 플레이어의 앞뒤를 칸 줄(Y) 기준으로 맞추는 컴포넌트입니다.
///
/// - 플레이어가 오브젝트의 바닥 줄과 같은 줄이거나 그보다 위(뒤)에 있으면 → 오브젝트가 플레이어를 가린다.
/// - 플레이어가 바닥 줄보다 아래(앞)에 있으면 → 플레이어가 오브젝트 앞에 보인다.
///
/// 오브젝트와 자식들의 SpriteRenderer 정렬 순서를 "원래 값 + 같은 만큼 이동"으로 바꾸기 때문에
/// 오브젝트 안의 그림끼리 앞뒤(몸통/그림자/이펙트)는 그대로 유지됩니다.
/// 나중에 생성되는 자식 그림(손 모양 교체 등)도 주기적으로 찾아 같이 맞춥니다.
/// 플레이어 사망 연출 중에는 원래 순서로 되돌립니다(사망 연출이 플레이어를 맨 위로 올리므로).
/// </summary>
public class PlayerDepthSorter : MonoBehaviour
{
    private const float RescanInterval = 0.25f;

    // 오브젝트의 바닥 줄(Y)을 알려주는 함수. null을 돌려주면 정렬을 건드리지 않는다.
    private Func<int?> _baseRow;

    private readonly Dictionary<SpriteRenderer, int> _baseOrders = new();
    private readonly List<SpriteRenderer> _scratch = new();
    private readonly List<SpriteRenderer> _dead = new();
    private int _minBase;
    private int _maxBase;
    private int _appliedShift;
    private float _nextScanTime;

    private GridPlayer _player;
    private SpriteRenderer _playerRenderer;

    /// <summary>
    /// owner 오브젝트에 정렬기를 붙인다(이미 있으면 바닥 줄 함수만 갱신).
    /// baseRow: 오브젝트가 서 있는 맨 아래 칸의 Y.
    /// </summary>
    public static PlayerDepthSorter Ensure(Component owner, Func<int?> baseRow)
    {
        if (owner == null)
            return null;

        PlayerDepthSorter sorter = owner.GetComponent<PlayerDepthSorter>();
        if (sorter == null)
            sorter = owner.gameObject.AddComponent<PlayerDepthSorter>();

        sorter._baseRow = baseRow;
        return sorter;
    }

    private void OnEnable()
    {
        _nextScanTime = 0f;
    }

    private void OnDisable()
    {
        // 꺼질 때는 원래 순서로 되돌려 다음 활성화 때 기준값이 어긋나지 않게 한다.
        ApplyShift(0);
    }

    private void LateUpdate()
    {
        if (Time.unscaledTime >= _nextScanTime)
        {
            ScanRenderers();
            _nextScanTime = Time.unscaledTime + RescanInterval;
        }

        ApplyShift(ComputeShift());
    }

    private int ComputeShift()
    {
        if (_baseOrders.Count == 0 || _baseRow == null)
            return 0;

        if (_player == null)
        {
            _player = FindFirstObjectByType<GridPlayer>();
            _playerRenderer = _player != null ? _player.GetComponent<SpriteRenderer>() : null;
        }

        if (_player == null || _playerRenderer == null || _player.IsDead)
            return 0;

        int? row = _baseRow();
        if (!row.HasValue)
            return 0;

        int playerOrder = _playerRenderer.sortingOrder;
        bool playerBehind = _player.GridPosition.y >= row.Value;

        // 가려야 하면 가장 낮은 그림도 플레이어보다 위로, 아니면 가장 높은 그림도 플레이어보다 아래로 옮긴다.
        // 이미 조건을 만족하면 원래 순서 그대로(이동 0).
        return playerBehind
            ? Mathf.Max(0, playerOrder + 1 - _minBase)
            : Mathf.Min(0, playerOrder - 1 - _maxBase);
    }

    // 자식 SpriteRenderer를 새로 찾아 원래 순서를 기록한다. 새로 생긴 그림은 아직 이동이 안 됐으므로
    // 지금 순서가 곧 원래 값이고, 현재 적용 중인 이동량만큼 바로 맞춰 준다.
    private void ScanRenderers()
    {
        _dead.Clear();
        foreach (KeyValuePair<SpriteRenderer, int> pair in _baseOrders)
        {
            if (pair.Key == null)
                _dead.Add(pair.Key);
        }

        foreach (SpriteRenderer gone in _dead)
            _baseOrders.Remove(gone);

        _scratch.Clear();
        GetComponentsInChildren(true, _scratch);
        foreach (SpriteRenderer sr in _scratch)
        {
            if (sr == null || _baseOrders.ContainsKey(sr))
                continue;

            // 다른 정렬기가 붙은 자식 오브젝트(별도 보스 파츠)는 그쪽에 맡긴다.
            PlayerDepthSorter owner = sr.GetComponentInParent<PlayerDepthSorter>(true);
            if (owner != this)
                continue;

            _baseOrders[sr] = sr.sortingOrder;
            sr.sortingOrder += _appliedShift;
        }

        _minBase = int.MaxValue;
        _maxBase = int.MinValue;
        foreach (int order in _baseOrders.Values)
        {
            _minBase = Mathf.Min(_minBase, order);
            _maxBase = Mathf.Max(_maxBase, order);
        }
    }

    private void ApplyShift(int shift)
    {
        if (shift == _appliedShift)
            return;

        foreach (KeyValuePair<SpriteRenderer, int> pair in _baseOrders)
        {
            if (pair.Key != null)
                pair.Key.sortingOrder = pair.Value + shift;
        }

        _appliedShift = shift;
    }
}
