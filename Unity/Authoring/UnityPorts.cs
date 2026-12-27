#nullable enable

using System;
using Dynein.Authoring;
using Unity.GraphToolkit.Editor;
using UnityEngine;

namespace Dynein.Unity.Authoring
{
    /// <summary>ベクトルポートと Transform 系ノード共通の部品</summary>
    static class UnityPorts
    {
        static Type? VectorPortType(VectorType type)
            => type == VectorType.Auto ? null : type == VectorType.Vector2 ? typeof(Vector2) : typeof(Vector3);

        public static void AddVectorInput(Node.IPortDefinitionContext context, string name, VectorType type)
        {
            var valueType = VectorPortType(type);
            FlowNodeBase.TrackPortType(context.AddInputPort(name).WithDataType(valueType ?? typeof(object)).WithDisplayName(FlowNodeBase.TypeLabel(name, valueType)).Build(), valueType);
        }

        public static void AddVectorOutput(Node.IPortDefinitionContext context, string name, VectorType type)
        {
            var valueType = VectorPortType(type);
            FlowNodeBase.TrackPortType(context.AddOutputPort(name).WithDataType(valueType ?? typeof(object)).WithDisplayName(FlowNodeBase.TypeLabel(name, valueType)).Build(), valueType);
        }

        public static void WarnIfNotConnected(FlowNodeBase node, string portName, string assetPath, string hint)
        {
            if (node.GetInputPortByName(portName)?.FirstConnectedPort == null)
                Debug.LogWarning(EditorL10n.Tr("Dynein: {0}: \"{1}\" is not connected ({2}) ({3})", node.GetType().Name, portName, hint, assetPath));
        }
    }
}
