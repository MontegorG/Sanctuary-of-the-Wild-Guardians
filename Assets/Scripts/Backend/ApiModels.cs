using System;

namespace Sanctuary.Backend
{
    // Mirrors the API's JSON (camelCase). JsonUtility needs public fields on [Serializable] classes.

    [Serializable]
    public class StartLoginResponse
    {
        public string loginId;
        public string userCode;
        public string verificationUri;
        public int expiresInSeconds;
        public int pollIntervalSeconds;
    }

    [Serializable]
    public class StartLoginRequest
    {
        public bool rememberDevice;
    }

    [Serializable]
    public class PollLoginRequest
    {
        public string loginId;
    }

    [Serializable]
    public class RefreshRequest
    {
        public string refreshToken;
    }

    [Serializable]
    public class PlayerDto
    {
        public string id;
        public string displayName;
        public string twitchLogin;
        public string createdAt;
    }

    /// <summary>Returned by sign-in polling and by /auth/refresh.</summary>
    [Serializable]
    public class PollLoginResponse
    {
        /// <summary>pending, complete, expired or failed.</summary>
        public string status;
        public int pollIntervalSeconds;
        /// <summary>Short-lived (about an hour). Sent as the Bearer token.</summary>
        public string sessionToken;
        public string expiresAt;
        /// <summary>Single use: renews the session via /auth/refresh and is replaced each time.</summary>
        public string refreshToken;
        public string refreshExpiresAt;
        public bool rememberDevice;
        public PlayerDto player;
    }
}
