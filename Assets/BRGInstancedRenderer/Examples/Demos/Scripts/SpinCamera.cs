using UnityEngine;

namespace BRGInstancedRenderer.DemoScenes
{
    public class SpinCamera : MonoBehaviour
    {
        public float SpinSpeed = 30;

        void Update()
        {
            transform.Rotate(0, SpinSpeed * Time.deltaTime, 0);
        }
    }
}
