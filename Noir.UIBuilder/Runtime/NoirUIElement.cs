using UnityEngine;

namespace Noir.UIBuilder
{
    /// <summary>Marks an object made by the UI Builder. Data only.</summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("")]
    public sealed class NoirUIElement : MonoBehaviour
    {
        [HideInInspector] public string id;
        [HideInInspector] public string spec; // the file entry applied last, without children
        [HideInInspector] public string source; // root only: the whole UI file
        [HideInInspector] public string theme;  // root only: GUID of the theme used
        [HideInInspector] public string colors; // theme colors applied last
    }
}
