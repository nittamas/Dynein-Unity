using UnityEngine;

namespace FourTempers
{
    /// <summary>
    /// <para>
    /// The color of a part. It is kept here instead of in a material, so that a character dragged from the
    /// Hierarchy into the Project during play becomes a prefab that keeps its colors.
    /// </para>
    /// <para>
    /// 部品の色。マテリアルではなくここに持つので、再生中のキャラクターを Hierarchy から Project へドラッグしても、
    /// 色の付いたプレハブになる。
    /// </para>
    /// </summary>
    [ExecuteAlways, RequireComponent(typeof(Renderer))]
    public sealed class Paint : MonoBehaviour
    {
        [SerializeField] Color color = Color.white;

        public void Set(Color newColor)
        {
            newColor.a = 1f;
            color = newColor;
            Apply();
        }

        void OnEnable() => Apply();
        void OnValidate() => Apply();

        void Apply()
        {
            var properties = new MaterialPropertyBlock();
            properties.SetColor("_BaseColor", color);
            GetComponent<Renderer>().SetPropertyBlock(properties);
        }
    }
}
