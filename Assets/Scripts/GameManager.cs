using UnityEngine;
using UnityEngine.SceneManagement;

public enum GameState { Playing, Won, Lost }

/// <summary>
/// Singleton: score (with kill combo), kills, high score, wave info, announcements,
/// pause (Esc / P), win/lose state, restart (press R when game is over).
/// </summary>
public class GameManager : MonoBehaviour
{
    public static GameManager Instance { get; private set; }

    public Health playerHealth;
    public float comboWindow = 3f;
    public int maxCombo = 4;

    public GameState State { get; private set; } = GameState.Playing;
    public int Score { get; private set; }
    public int Kills { get; private set; }
    public int HighScore { get; private set; }
    public int Combo { get; private set; } = 1;
    public float ComboTimeLeft => Mathf.Max(0f, comboUntil - Time.time);
    public int Wave { get; private set; }
    public int TotalWaves { get; private set; }
    public bool IsPaused { get; private set; }
    /// <summary>True while the player can act (not paused, not game over).</summary>
    public bool IsActive => State == GameState.Playing && !IsPaused;

    public string Announcement { get; private set; } = "";
    public float AnnouncementUntil { get; private set; }

    float comboUntil;
    int comboKills;
    const string HighScoreKey = "ZW_HighScore";

    void Awake()
    {
        Instance = this;
        Time.timeScale = 1f;
        HighScore = PlayerPrefs.GetInt(HighScoreKey, 0);
    }

    void Start()
    {
        if (playerHealth != null) playerHealth.OnDied += Lose;
    }

    void Update()
    {
        if (State != GameState.Playing && Input.GetKeyDown(KeyCode.R))
        {
            Time.timeScale = 1f;
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
        }

        if (State == GameState.Playing)
        {
            if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.P)) SetPaused(!IsPaused);
            else if (IsPaused && Input.GetMouseButtonDown(0)) SetPaused(false);
        }

        if (Combo > 1 && Time.time > comboUntil) { Combo = 1; comboKills = 0; }
    }

    void OnApplicationFocus(bool focus)
    {
        if (!focus && State == GameState.Playing && !IsPaused) SetPaused(true);
    }

    public void SetPaused(bool pause)
    {
        IsPaused = pause;
        Time.timeScale = pause ? 0f : 1f;
        Cursor.lockState = pause ? CursorLockMode.None : CursorLockMode.Locked;
        Cursor.visible = pause;
    }

    /// <summary>Adds score multiplied by the current kill combo.</summary>
    public void AddScore(int amount) { Score += amount * Combo; SaveHighScore(); }

    public void RegisterKill(bool headshot)
    {
        Kills++;
        comboUntil = Time.time + comboWindow;
        comboKills++;
        Combo = Mathf.Clamp(1 + comboKills / 3, 1, maxCombo);   // +1 multiplier every 3 quick kills
        if (headshot) Score += 50;
        SaveHighScore();
    }

    public void SetWave(int wave, int total) { Wave = wave; TotalWaves = total; }

    public void Announce(string text, float seconds = 2.5f)
    {
        Announcement = text;
        AnnouncementUntil = Time.unscaledTime + seconds;
    }

    public void Win()  { EndGame(GameState.Won); }
    void Lose()        { EndGame(GameState.Lost); }

    void SaveHighScore()
    {
        if (Score > HighScore) { HighScore = Score; PlayerPrefs.SetInt(HighScoreKey, HighScore); }
    }

    void EndGame(GameState s)
    {
        if (State != GameState.Playing) return;
        State = s;
        IsPaused = false;
        Time.timeScale = 1f;
        PlayerPrefs.Save();
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }
}
