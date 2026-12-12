using System.Collections;
using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(fileName = "Item", menuName = "Scriptable Objects/Item")]
public class ItemSO : ScriptableObject
{
    [Header("Properties")] 
    public Sprite itemSprite;
    public string itemName;
    public Vector3 itemPositionOffset;
    public Quaternion itemRotationOffset;
    public ItemType type;
    
    [Header("Loot values (three values per item, see design doc: Лут и экономика)")]
    [Tooltip("Цена на чёрном рынке, тенге")]
    public int minPrice;
    public int maxPrice;
    [Tooltip("Концентрация радиации (идёт в квоту зоны)")]
    public int minRadiation;
    public int maxRadiation;
    [Tooltip("Содержание бензина, литры (только у топливных вещей)")]
    public int minFuel;
    public int maxFuel;

    [Header("Carrying")]
    [Tooltip("Тяжёлая вещь (бочка, холодильник): нести вдвоём. Механика переноса будет позже.")]
    public bool needsTwoCarriers;
    
    
    [Header("IK position (skip if dont need)")]
    public Vector3 rightHandPosition;
    public Quaternion rightHandRotation;
}

public enum ItemType
{
    Melee,
    Simple,
    Gun
}