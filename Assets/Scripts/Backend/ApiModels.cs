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
    public class PollLoginRequest
    {
        public string loginId;
    }

    [Serializable]
    public class PlayerDto
    {
        public string id;
        public string displayName;
        public string twitchLogin;
        public string createdAt;
    }

    [Serializable]
    public class PollLoginResponse
    {
        /// <summary>pending, complete, expired or failed.</summary>
        public string status;
        public int pollIntervalSeconds;
        public string sessionToken;
        public string expiresAt;
        public PlayerDto player;
    }
}
