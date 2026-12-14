using CombatSandbox.Demo;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DummyWarMod.CameraTools
{
    /// <summary>
    /// Cinematic Director Free-Cam &amp; Slow-Mo Mode (toggle via F9 or Hold Y radial menu):
    /// Smooth damped WASD+Q/E flight + slow-mo speed presets (1=0.1x, 2=0.25x, 3=0.5x, 4=1.0x),
    /// with guaranteed Time.timeScale and camera restore on exit or scene unload.
    /// </summary>
    public sealed class DirectorCameraSystem : MonoBehaviour
    {
        public static DirectorCameraSystem Instance { get; private set; }

        private bool active;
        private Camera directorCam;
        private Camera prevMainCam;
        private float savedTimeScale = 1f;
        private float savedFixedDelta = 0.02f;
        private float currentSlowMo = 0.25f;

        private float yaw;
        private float pitch;
        private Vector3 velocity;

        public bool IsActive => active;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (active) ExitDirectorMode();
            if (Instance == this) Instance = null;
        }

        private void OnSceneLoaded(Scene s, LoadSceneMode mode)
        {
            if (active) ExitDirectorMode();
        }

        public void ToggleDirectorMode()
        {
            if (active) ExitDirectorMode();
            else EnterDirectorMode();
        }

        public void EnterDirectorMode()
        {
            if (active) return;
            Camera src = ModCameraUtil.GetActiveCamera();
            if (src == null) return;

            prevMainCam = src;
            savedTimeScale = Time.timeScale > 0.01f ? Time.timeScale : 1f;
            savedFixedDelta = Time.fixedDeltaTime > 0.0005f ? Time.fixedDeltaTime : 0.02f;

            GameObject go = new GameObject("ModDirectorFreeCam");
            directorCam = go.AddComponent<Camera>();
            directorCam.CopyFrom(src);
            directorCam.depth = src.depth + 5f;
            go.transform.position = src.transform.position;
            go.transform.rotation = src.transform.rotation;

            Vector3 euler = go.transform.eulerAngles;
            yaw = euler.y;
            pitch = euler.x > 180f ? euler.x - 360f : euler.x;
            velocity = Vector3.zero;
            active = true;

            ApplySlowMo(0.25f);
            BattleDirector.Instance?.Notice?.Invoke("[Кинокамера] WASD+Q/E полёт | 1..4 скорость (0.1x..1x) | F9 выход");
        }

        public void ExitDirectorMode()
        {
            if (!active) return;
            active = false;
            if (directorCam != null)
            {
                Destroy(directorCam.gameObject);
                directorCam = null;
            }
            Time.timeScale = savedTimeScale;
            Time.fixedDeltaTime = savedFixedDelta;
            BattleDirector.Instance?.Notice?.Invoke("[Кинокамера] Выключена");
        }

        private void ApplySlowMo(float scale)
        {
            currentSlowMo = Mathf.Clamp(scale, 0.05f, 1.0f);
            Time.timeScale = currentSlowMo;
            Time.fixedDeltaTime = Mathf.Max(0.002f, savedFixedDelta * currentSlowMo);
        }

        private void Update()
        {
            if (!TestLab.TestLabConfig.IsHeadless && !GameMenu.Blocking && !UI.ModUI.IsAnyWindowOpen && !SandboxEditor.Typing && Input.GetKeyDown(KeyCode.F9))
            {
                ToggleDirectorMode();
                return;
            }

            if (!active || directorCam == null) return;

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                DummyWarMod.UI.ModUI.ConsumeEscapeThisFrame();
                ExitDirectorMode();
                return;
            }

            if (Input.GetKeyDown(KeyCode.Alpha1)) ApplySlowMo(0.10f);
            else if (Input.GetKeyDown(KeyCode.Alpha2)) ApplySlowMo(0.25f);
            else if (Input.GetKeyDown(KeyCode.Alpha3)) ApplySlowMo(0.50f);
            else if (Input.GetKeyDown(KeyCode.Alpha4)) ApplySlowMo(1.00f);

            float udt = ModCameraUtil.SafeClampDt(Time.unscaledDeltaTime);
            yaw += Input.GetAxisRaw("Mouse X") * 2.2f;
            pitch = Mathf.Clamp(pitch - Input.GetAxisRaw("Mouse Y") * 2.2f, -85f, 85f);
            directorCam.transform.rotation = Quaternion.Euler(pitch, yaw, 0f);

            Vector3 move = Vector3.zero;
            if (Input.GetKey(KeyCode.W)) move += directorCam.transform.forward;
            if (Input.GetKey(KeyCode.S)) move -= directorCam.transform.forward;
            if (Input.GetKey(KeyCode.D)) move += directorCam.transform.right;
            if (Input.GetKey(KeyCode.A)) move -= directorCam.transform.right;
            if (Input.GetKey(KeyCode.E) || Input.GetKey(KeyCode.Space)) move += Vector3.up;
            if (Input.GetKey(KeyCode.Q) || Input.GetKey(KeyCode.LeftControl)) move -= Vector3.up;

            float speed = Input.GetKey(KeyCode.LeftShift) ? 18f : 7.5f;
            Vector3 targetVel = move.sqrMagnitude > 0.01f ? move.normalized * speed : Vector3.zero;
            velocity = Vector3.Lerp(velocity, targetVel, 1f - Mathf.Exp(-10f * udt));
            directorCam.transform.position += velocity * udt;
        }
    }
}
