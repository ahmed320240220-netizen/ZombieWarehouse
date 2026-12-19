using UnityEngine;

/// <summary>HUD drawn with OnGUI (no Canvas setup needed): health, stamina, ammo + reload bar, score, combo,
/// kills, wave banner, weapon name + upgrade panel, dynamic crosshair, hit marker (gold on headshot), low-health vignette, pause + end screens.</summary>
public class GameHUD : MonoBehaviour
{
    public Health playerHealth;
    public WeaponShooting weapon;

    float hitMarkerUntil, damageFlashUntil;
    bool lastHeadshot;
    GUIStyle big, mid, small, center, smallC;
    Texture2D white;
    PlayerController pc;
    WeaponUpgrades upg;

    void Start()
    {
        white = Texture2D.whiteTexture;
        if (weapon != null)
        {
            weapon.OnHitDetailed += hs => { hitMarkerUntil = Time.time + 0.12f; lastHeadshot = hs; };
            pc = weapon.GetComponentInParent<PlayerController>();
        }
        if (playerHealth != null) playerHealth.OnDamaged += _ => damageFlashUntil = Time.time + 0.2f;
    }

    void DrawRect(float x, float y, float w, float h, Color c)
    {
        GUI.color = c; GUI.DrawTexture(new Rect(x, y, w, h), white); GUI.color = Color.white;
    }

    void Label(Rect r, string text, GUIStyle style, Color c)
    {
        Color old = style.normal.textColor;
        // simple drop shadow for readability
        style.normal.textColor = new Color(0, 0, 0, 0.8f);
        GUI.Label(new Rect(r.x + 2, r.y + 2, r.width, r.height), text, style);
        style.normal.textColor = c;
        GUI.Label(r, text, style);
        style.normal.textColor = old;
    }

    void OnGUI()
    {
        if (big == null)
        {
            big = new GUIStyle(GUI.skin.label) { fontSize = 48, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            mid = new GUIStyle(GUI.skin.label) { fontSize = 22, fontStyle = FontStyle.Bold };
            small = new GUIStyle(GUI.skin.label) { fontSize = 16, fontStyle = FontStyle.Bold };
            center = new GUIStyle(GUI.skin.label) { fontSize = 22, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            smallC = new GUIStyle(GUI.skin.label) { fontSize = 17, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
        }
        float w = Screen.width, h = Screen.height;
        GameManager gm = GameManager.Instance;
        if (gm == null || playerHealth == null || weapon == null) return;
        if (upg == null) upg = weapon.GetComponent<WeaponUpgrades>();   // added to the camera at runtime by WeaponShooting

        // Damage flash + low-health pulsing vignette
        if (Time.time < damageFlashUntil) DrawRect(0, 0, w, h, new Color(1, 0, 0, 0.25f));
        float hp = playerHealth.Percent;
        if (hp < 0.3f && !playerHealth.IsDead)
        {
            float pulse = 0.12f + 0.1f * Mathf.Sin(Time.time * 6f);
            float edge = 60f;
            Color v = new Color(0.8f, 0, 0, pulse + (0.3f - hp));
            DrawRect(0, 0, w, edge, v); DrawRect(0, h - edge, w, edge, v);
            DrawRect(0, 0, edge, h, v); DrawRect(w - edge, 0, edge, h, v);
        }

        // Dynamic crosshair: gap widens with weapon spread
        float gap = 4f + weapon.CurrentSpread * 5f;
        Color cc = Color.white;
        DrawRect(w / 2 - 1, h / 2 - gap - 10, 2, 10, cc);
        DrawRect(w / 2 - 1, h / 2 + gap, 2, 10, cc);
        DrawRect(w / 2 - gap - 10, h / 2 - 1, 10, 2, cc);
        DrawRect(w / 2 + gap, h / 2 - 1, 10, 2, cc);
        if (Time.time < hitMarkerUntil)
            DrawRect(w / 2 - 12, h / 2 - 12, 24, 24, lastHeadshot ? new Color(1f, 0.85f, 0.1f, 0.7f) : new Color(1, 0.2f, 0.2f, 0.5f));

        // Health bar
        DrawRect(20, h - 50, 304, 28, Color.black);
        DrawRect(22, h - 48, 300 * hp, 24, Color.Lerp(Color.red, Color.green, hp));
        Label(new Rect(20, h - 85, 300, 30), "HEALTH", mid, Color.white);

        // Stamina bar
        if (pc != null)
        {
            float sp = pc.Stamina / pc.maxStamina;
            DrawRect(20, h - 18, 304, 8, Color.black);
            DrawRect(21, h - 17, 302 * sp, 6, sp < 0.25f ? new Color(1, 0.5f, 0.1f) : new Color(0.3f, 0.7f, 1f));
        }

        // Ammo (+ reload progress bar, red when low)
        bool lowAmmo = weapon.AmmoInMag <= weapon.magazineSize * 0.25f;
        string ammo = weapon.IsReloading ? "RELOADING..." : weapon.AmmoInMag + " / " + weapon.Reserve;
        Label(new Rect(w - 260, h - 55, 240, 40), ammo, mid, lowAmmo && !weapon.IsReloading ? new Color(1, 0.35f, 0.3f) : Color.white);
        if (weapon.IsReloading)
        {
            DrawRect(w - 260, h - 20, 200, 8, Color.black);
            DrawRect(w - 259, h - 19, 198 * weapon.ReloadProgress, 6, Color.white);
        }
        else if (weapon.AmmoInMag == 0 && weapon.Reserve == 0)
            Label(new Rect(w - 260, h - 85, 240, 30), "OUT OF AMMO!", mid, Color.red);
        if (upg != null)
            Label(new Rect(w - 300, h - 112, 280, 26), upg.WeaponName, small, upg.Level >= upg.MaxLevel ? new Color(0.4f, 0.9f, 1f) : new Color(1f, 0.85f, 0.2f));

        // Score / best / kills / wave / combo
        Label(new Rect(20, 15, 300, 30), "SCORE: " + gm.Score, mid, Color.white);
        Label(new Rect(20, 45, 300, 25), "BEST: " + gm.HighScore + "   KILLS: " + gm.Kills, small, new Color(0.8f, 0.8f, 0.8f));
        Label(new Rect(w - 260, 15, 240, 30), "WAVE " + gm.Wave + " / " + gm.TotalWaves, mid, Color.white);
        if (gm.Combo > 1)
        {
            Label(new Rect(20, 70, 300, 30), "COMBO x" + gm.Combo, mid, new Color(1f, 0.8f, 0.1f));
            DrawRect(20, 100, 150 * (gm.ComboTimeLeft / gm.comboWindow), 4, new Color(1f, 0.8f, 0.1f));
        }

        // Wave announcement banner
        if (Time.unscaledTime < gm.AnnouncementUntil && gm.State == GameState.Playing)
        {
            float a = Mathf.Clamp01((gm.AnnouncementUntil - Time.unscaledTime) / 0.6f);
            big.normal.textColor = new Color(1, 1, 1, a);
            GUI.Label(new Rect(0, h * 0.2f, w, 80), gm.Announcement, big);
        }

        // Weapon upgrade panel (shown under the wave banner when a new wave upgrades the rifle)
        if (upg != null && Time.unscaledTime < upg.BannerUntil && gm.State == GameState.Playing)
        {
            float a = Mathf.Clamp01((upg.BannerUntil - Time.unscaledTime) / 0.6f);
            int n = upg.UpgradeLines.Count;
            float bw = 540f, bh = 46f + n * 24f;
            float bx = (w - bw) / 2f, by = h * 0.2f + 90f;
            DrawRect(bx, by, bw, bh, new Color(0, 0, 0, 0.55f * a));
            DrawRect(bx, by, bw, 3f, new Color(1f, 0.8f, 0.1f, a));
            Label(new Rect(bx, by + 6f, bw, 30f), upg.UpgradeTitle, center, new Color(1f, 0.85f, 0.2f, a));
            for (int i = 0; i < n; i++)
                Label(new Rect(bx, by + 40f + i * 24f, bw, 24f), upg.UpgradeLines[i], smallC, new Color(1f, 1f, 1f, a));
        }

        // Pause screen
        if (gm.IsPaused)
        {
            DrawRect(0, 0, w, h, new Color(0, 0, 0, 0.6f));
            big.normal.textColor = Color.white;
            GUI.Label(new Rect(0, h / 2 - 80, w, 80), "PAUSED", big);
            Label(new Rect(0, h / 2, w, 40), "Click or press Esc / P to resume", center, Color.white);
        }

        // End screens
        if (gm.State != GameState.Playing)
        {
            DrawRect(0, 0, w, h, new Color(0, 0, 0, 0.7f));
            big.normal.textColor = gm.State == GameState.Won ? Color.green : Color.red;
            GUI.Label(new Rect(0, h / 2 - 100, w, 80), gm.State == GameState.Won ? "YOU SURVIVED!" : "YOU DIED", big);
            Label(new Rect(0, h / 2 - 10, w, 40), "Score: " + gm.Score + "   Kills: " + gm.Kills + "   Best: " + gm.HighScore, center, Color.white);
            Label(new Rect(0, h / 2 + 30, w, 40), "Press R to restart", center, Color.white);
        }
    }
}
