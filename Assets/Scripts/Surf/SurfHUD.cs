using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Surfmancer
{
    /// <summary>
    /// uGUI HUD: speed, movement state, charges (one crystal per charge), remaining track length,
    /// timer, rings and flash messages.
    /// </summary>
    public class SurfHUD : MonoBehaviour
    {
        [Header("Sources")]
        public SurferController surfer;
        public IceTrackBuilder builder;

        [Header("Speed")]
        public Text speedText;
        public Image speedFill;
        public Text stateText;
        public float speedBarMax = 80f;

        [Header("Charges")]
        public RectTransform chargesRoot;
        public Image chargeTemplate;
        public Image trackFill;
        public CanvasGroup trackGroup;
        public Color chargeFull = new Color(0.55f, 0.95f, 1f, 1f);
        public Color chargeEmpty = new Color(1f, 1f, 1f, 0.12f);

        [Header("Run")]
        public Text timerText;
        public Text ringsText;

        [Header("Messages")]
        public Text messageText;
        public CanvasGroup messageGroup;

        readonly List<Image> chargeIcons = new List<Image>();
        float messageTimer;
        int lastCharges = -1;
        float chargePulse;

        void OnEnable() => SurfGame.MessageRaised += ShowMessage;
        void OnDisable() => SurfGame.MessageRaised -= ShowMessage;

        void Start()
        {
            if (chargeTemplate != null) chargeTemplate.gameObject.SetActive(false);
            if (messageGroup != null) messageGroup.alpha = 0f;
        }

        void Update()
        {
            if (surfer == null || builder == null) return;

            float speed = surfer.Speed;
            if (speedText != null) speedText.text = $"{speed:0}<size=22> m/s</size>";
            if (speedFill != null)
            {
                speedFill.fillAmount = Mathf.Clamp01(speed / speedBarMax);
                speedFill.color = Color.Lerp(new Color(0.55f, 0.95f, 1f), new Color(1f, 0.55f, 0.9f), Mathf.Clamp01((speed - 30f) / 40f));
            }
            if (stateText != null) stateText.text = StateLabel();

            UpdateCharges();

            if (trackGroup != null)
                trackGroup.alpha = Mathf.MoveTowards(trackGroup.alpha, builder.IsBuilding ? 1f : 0.25f, Time.deltaTime * 4f);
            if (trackFill != null) trackFill.fillAmount = builder.BuildRemaining01;

            var game = SurfGame.Instance;
            if (game != null)
            {
                if (timerText != null) timerText.text = SurfGame.FormatTime(game.RunTime);
                if (ringsText != null) ringsText.text = $"RINGS  {game.RingsCollected}/{game.RingsTotal}";
            }

            if (messageGroup != null)
            {
                messageTimer -= Time.unscaledDeltaTime;
                messageGroup.alpha = Mathf.Clamp01(messageTimer / 0.4f);
            }
        }

        string StateLabel()
        {
            switch (surfer.State)
            {
                case SurferController.MoveState.Ride: return builder.IsBuilding ? "FREEZING" : "RIDING";
                case SurferController.MoveState.Ground: return "GROUND";
                case SurferController.MoveState.Water: return surfer.HorizontalSpeed > surfer.skimSpeed ? "SKIMMING" : "SWIMMING";
                default: return "AIR";
            }
        }

        void UpdateCharges()
        {
            if (chargesRoot == null || chargeTemplate == null) return;

            while (chargeIcons.Count < builder.maxCharges)
            {
                var icon = Instantiate(chargeTemplate, chargesRoot);
                icon.gameObject.SetActive(true);
                chargeIcons.Add(icon);
            }
            for (int i = 0; i < chargeIcons.Count; i++)
                chargeIcons[i].gameObject.SetActive(i < builder.maxCharges);

            if (lastCharges >= 0 && builder.charges > lastCharges) chargePulse = 1f;
            lastCharges = builder.charges;
            chargePulse = Mathf.MoveTowards(chargePulse, 0f, Time.deltaTime * 2.5f);

            for (int i = 0; i < builder.maxCharges && i < chargeIcons.Count; i++)
            {
                bool full = i < builder.charges;
                chargeIcons[i].color = full ? chargeFull : chargeEmpty;
                float s = full ? 1f + chargePulse * 0.35f : 0.85f;
                chargeIcons[i].rectTransform.localScale = Vector3.one * s;
            }
        }

        void ShowMessage(string msg, Color color)
        {
            if (messageText == null) return;
            messageText.text = msg;
            messageText.color = color;
            messageTimer = 2f;
        }
    }
}
