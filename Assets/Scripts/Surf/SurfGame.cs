using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Surfmancer
{
    /// <summary>
    /// Run flow: start menu -> playing -> (pause) -> finish. Timer, rings, checkpoints, respawn.
    /// </summary>
    public class SurfGame : MonoBehaviour
    {
        public enum GameState { Menu, Playing, Paused, Finished }

        public static SurfGame Instance { get; private set; }
        public static bool InputEnabled => Instance == null || Instance.State == GameState.Playing;
        public static event Action<string, Color> MessageRaised;

        public static void Notify(string message, Color color) => MessageRaised?.Invoke(message, color);

        [Header("References")]
        public SurferController surfer;
        public IceTrackBuilder builder;
        public SurfCamera surfCamera;
        public Transform spawnPoint;

        [Header("UI")]
        public GameObject startPanel;
        public GameObject pausePanel;
        public GameObject finishPanel;
        public Text finishText;
        public Button startButton;
        public Button resumeButton;
        public Button[] restartButtons;

        [Header("Rules")]
        public float killHeight = -30f;
        public float respawnSpeed = 8f;

        public GameState State { get; private set; } = GameState.Menu;
        public float RunTime { get; private set; }
        public float TopSpeed { get; private set; }
        public int RingsCollected { get; private set; }
        public int RingsTotal => rings.Count;
        public bool CanFinish => RingsCollected >= RingsTotal - 1;

        readonly List<SurfRing> rings = new List<SurfRing>();
        Vector3 checkpointPos;
        Vector3 checkpointFwd;

        void Awake()
        {
            Instance = this;
            rings.AddRange(FindObjectsByType<SurfRing>(FindObjectsSortMode.None));
            if (spawnPoint != null)
            {
                checkpointPos = spawnPoint.position;
                checkpointFwd = spawnPoint.forward;
            }

            if (startButton != null) startButton.onClick.AddListener(StartRun);
            if (resumeButton != null) resumeButton.onClick.AddListener(Resume);
            if (restartButtons != null)
                foreach (var b in restartButtons)
                    if (b != null) b.onClick.AddListener(Restart);
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            Time.timeScale = 1f;
        }

        void Start()
        {
            Application.targetFrameRate = 120;
            SetState(GameState.Menu);
            if (spawnPoint != null && surfer != null)
            {
                surfer.Teleport(spawnPoint.position, spawnPoint.forward, 0f);
                if (surfCamera != null) surfCamera.SetYaw(spawnPoint.eulerAngles.y);
            }
        }

        void Update()
        {
            switch (State)
            {
                case GameState.Menu:
                    if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.Space)) StartRun();
                    break;
                case GameState.Playing:
                    RunTime += Time.deltaTime;
                    TopSpeed = Mathf.Max(TopSpeed, surfer.Speed);
                    if (Input.GetKeyDown(KeyCode.Escape)) SetState(GameState.Paused);
                    if (Input.GetKeyDown(KeyCode.R)) Respawn();
                    if (surfer.transform.position.y < killHeight) Respawn();
                    break;
                case GameState.Paused:
                    if (Input.GetKeyDown(KeyCode.Escape)) Resume();
                    break;
                case GameState.Finished:
                    if (Input.GetKeyDown(KeyCode.Return)) Restart();
                    break;
            }
        }

        void SetState(GameState s)
        {
            State = s;
            bool playing = s == GameState.Playing;
            Time.timeScale = s == GameState.Paused ? 0f : 1f;
            Cursor.lockState = playing ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !playing;
            if (startPanel != null) startPanel.SetActive(s == GameState.Menu);
            if (pausePanel != null) pausePanel.SetActive(s == GameState.Paused);
            if (finishPanel != null) finishPanel.SetActive(s == GameState.Finished);
        }

        public void StartRun()
        {
            if (State != GameState.Menu) return;
            RunTime = 0f;
            TopSpeed = 0f;
            SetState(GameState.Playing);
            Notify("HOLD LMB TO DRAW ICE", new Color(0.7f, 0.95f, 1f));
        }

        public void Resume()
        {
            if (State == GameState.Paused) SetState(GameState.Playing);
        }

        public void Restart()
        {
            Time.timeScale = 1f;
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex >= 0
                ? SceneManager.GetActiveScene().path
                : SceneManager.GetActiveScene().name);
        }

        public void Respawn()
        {
            builder.ClearTracks();
            builder.RefillCharges();
            surfer.Teleport(checkpointPos, checkpointFwd, respawnSpeed);
            if (surfCamera != null) surfCamera.SetYaw(Quaternion.LookRotation(checkpointFwd).eulerAngles.y);
            Notify("RESPAWNED", new Color(1f, 0.8f, 0.5f));
        }

        public void OnRingCollected(SurfRing ring, SurferController who, float boost)
        {
            RingsCollected++;
            who.AddSpeed(boost);

            if (ring.isFinish)
            {
                Finish();
                return;
            }

            Vector3 fwd = ring.transform.forward;
            Vector3 flat = new Vector3(fwd.x, 0, fwd.z);
            checkpointFwd = flat.sqrMagnitude > 0.01f ? flat.normalized : Vector3.forward;
            checkpointPos = ring.transform.position + checkpointFwd * 3f;
            Notify($"RING {RingsCollected}/{RingsTotal}  +1 CHARGE", new Color(0.5f, 1f, 0.9f));
        }

        void Finish()
        {
            SetState(GameState.Finished);
            if (finishText != null)
            {
                finishText.text = $"RUN COMPLETE\n\nTime  {FormatTime(RunTime)}\nTop speed  {TopSpeed:0} m/s\nRings  {RingsCollected}/{RingsTotal}";
            }
        }

        public static string FormatTime(float t)
        {
            int m = (int)(t / 60f);
            float s = t - m * 60f;
            return $"{m:00}:{s:00.00}";
        }
    }
}
