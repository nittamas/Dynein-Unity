using System;
using UnityEngine;

namespace FourTempers
{
    public enum WeaponKind { Sword, Spear, Boomerang, Hammer, FryingPan }

    /// <summary>
    /// <para>
    /// Data of a weapon. A weapon is a stick held by a hand at the center of the body, so a swing is nothing
    /// but a turn of the hand between three poses (x: up/down, y: left/right, z: push/pull).
    /// </para>
    /// <para>
    /// 武器のデータ。武器は、体の中心にある手が持つ棒として扱う。そのため、振る動きは手を 3 つの姿勢の間で回すだけでよい
    /// (x: 上下、y: 左右、z: 突く / 引く)。
    /// </para>
    /// </summary>
    public sealed class Weapon
    {
        /// <summary>Reach and total angle of the area it hits. A flying weapon hits what it touches instead.</summary>
        public float reach, angle;
        /// <summary>How far in front of the body that area is centered, and how hard a hit sends the victim flying.</summary>
        public float ahead, power = 13f;
        /// <summary>A weapon that hits all around comes down on the floor.</summary>
        public bool slams => angle >= 360f;
        public bool flies;
        public Vector3 rest, raised, swung;
        /// <summary>Adds the visible parts to a transform. The tip points along +z.</summary>
        public Action<Transform> Build;

        static readonly Color steel = new(0.82f, 0.85f, 0.9f), wood = new(0.6f, 0.4f, 0.25f), dark = new(0.2f, 0.2f, 0.24f);

        static readonly Weapon[] all =
        {
            new() // Sword
            {
                reach = 2.1f, angle = 150f,
                rest = new(-35, 60, 0), raised = new(0, 150, 0), swung = new(0, -110, 0),
                Build = hand =>
                {
                    Toy.Part(PrimitiveType.Cube, hand, new(0, 0, 1.25f), new(0.2f, 0.07f, 1.2f), steel);
                    Toy.Part(PrimitiveType.Cube, hand, new(0, 0, 0.65f), new(0.5f, 0.12f, 0.1f), wood);
                },
            },
            new() // Spear
            {
                reach = 3.7f, angle = 24f,
                rest = new(-60, 20, 0), raised = new(0, 8, -1.1f), swung = new(0, 0, 1.3f),
                Build = hand =>
                {
                    Toy.Part(PrimitiveType.Cube, hand, new(0.3f, 0, 0.9f), new(0.09f, 0.09f, 2.2f), wood);
                    Toy.Part(PrimitiveType.Cube, hand, new(0.3f, 0, 2.15f), new(0.24f, 0.24f, 0.24f), steel).localRotation = Quaternion.Euler(0, 45, 0);
                },
            },
            new() // Boomerang
            {
                reach = 9f, angle = 5f, flies = true,
                rest = new(-20, 60, 0), raised = new(-20, 160, 0), swung = new(0, -60, 0),
                Build = hand =>
                {
                    Toy.Part(PrimitiveType.Cube, hand, new(0.2f, 0, 0.8f), new(0.22f, 0.1f, 0.75f), wood).localRotation = Quaternion.Euler(0, 45, 0);
                    Toy.Part(PrimitiveType.Cube, hand, new(-0.2f, 0, 0.8f), new(0.22f, 0.1f, 0.75f), wood).localRotation = Quaternion.Euler(0, -45, 0);
                },
            },
            new() // Hammer
            {
                reach = 3.5f, angle = 360f, power = 20f,
                rest = new(-50, 40, 0), raised = new(-140, 0, 0), swung = new(25, 0, 0),
                Build = hand =>
                {
                    Toy.Part(PrimitiveType.Cube, hand, new(0, 0, 1f), new(0.12f, 0.12f, 1.4f), wood);
                    Toy.Part(PrimitiveType.Cube, hand, new(0, 0, 1.7f), new(0.7f, 1.1f, 0.7f), dark);
                },
            },
            new() // Frying pan
            {
                reach = 1.8f, angle = 360f, ahead = 1.4f, power = 21f,
                rest = new(-40, 50, 0), raised = new(-130, 0, 0), swung = new(18, 0, 0),
                Build = hand =>
                {
                    Toy.Part(PrimitiveType.Cube, hand, new(0, 0, 0.8f), new(0.12f, 0.1f, 0.7f), wood);
                    Toy.Part(PrimitiveType.Cylinder, hand, new(0, 0, 1.5f), new(0.95f, 0.08f, 0.95f), dark);
                    Toy.Part(PrimitiveType.Cylinder, hand, new(0, 0.05f, 1.5f), new(0.75f, 0.06f, 0.75f), steel);
                },
            },
        };

        public static Weapon Get(WeaponKind kind) => all[(int)kind];
    }
}
