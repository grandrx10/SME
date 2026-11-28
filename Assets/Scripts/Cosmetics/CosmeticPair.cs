using UnityEngine;

namespace SuddenMageEncounter
{
    /// <summary>
    /// On a cosmetic prefab's child "Pair": the other half of a pair (the right shoe, when the prefab itself is the left
    /// one), and where it goes by default on its own bone. Worn on a body it hangs off that bone (so each foot carries its
    /// own); anywhere else (icons, previews) it stays where it is under the first half.
    /// </summary>
    public class CosmeticPair : MonoBehaviour
    {
        public const string ChildName = "Pair";
        public string bone = "Leg R.003";
        public Vector3 position;
        public Quaternion rotation = Quaternion.identity;
    }
}
