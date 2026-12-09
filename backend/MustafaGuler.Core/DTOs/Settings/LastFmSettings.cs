namespace MustafaGuler.Core.DTOs.Settings
{
    public class LastFmSettings
    {
        public bool Enabled { get; set; }
        public string ApiKey { get; set; } = string.Empty;
        public string Username { get; set; } = string.Empty;
    }
}
