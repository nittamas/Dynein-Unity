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

        void OnEnable()
        {
            var renderer = GetComponent<Renderer>();
            // A prefab made for another render pipeline has lost its material: use the one of this pipeline.
            if (renderer.sharedMaterial == null) renderer.sharedMaterial = Toy.material;
            if (renderer.sharedMaterial == null)
            {
                var primitive = GameObject.CreatePrimitive(PrimitiveType.Quad);
                renderer.sharedMaterial = primitive.GetComponent<Renderer>().sharedMaterial;
                DestroyImmediate(primitive);
            }
            Apply();
        }

        void OnValidate() => Apply();

        void Apply()
        {
            var properties = new MaterialPropertyBlock();
            properties.SetColor("_BaseColor", color); // URP and HDRP
            properties.SetColor("_Color", color); // Built-in Render Pipeline
            GetComponent<Renderer>().SetPropertyBlock(properties);
        }
    }
}
