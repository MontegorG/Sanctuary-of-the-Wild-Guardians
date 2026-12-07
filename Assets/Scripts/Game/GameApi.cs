using System;
using System.Collections;
using Sanctuary.Backend;
using UnityEngine;

namespace Sanctuary.Game
{
    /// <summary>
    /// Typed calls for the sanctuary, clinic, gear and mission endpoints.
    /// Each call reports either the parsed result or a player-friendly error message.
    /// </summary>
    public class GameApi
    {
        private readonly Func<string> _token;

        public GameApi(Func<string> sessionToken)
        {
            _token = sessionToken;
        }

        /// <summary>Raised when the server says the session is no longer valid (401).</summary>
        public event Action SessionExpired;

        public IEnumerator GetSanctuary(Action<SanctuaryState> ok, Action<string> fail) =>
            Get("/sanctuary", ok, fail);

        public IEnumerator UpgradeBuilding(string buildingId, Action<SanctuaryActionResponse> ok, Action<string> fail) =>
            Post($"/sanctuary/buildings/{Uri.EscapeDataString(buildingId)}/upgrade", null, ok, fail);

        public IEnumerator Admit(string animalId, Action<SanctuaryActionResponse> ok, Action<string> fail) =>
            Post($"/sanctuary/animals/{animalId}/admit", null, ok, fail);

        public IEnumerator Release(string animalId, Action<SanctuaryActionResponse> ok, Action<string> fail) =>
            Post($"/sanctuary/animals/{animalId}/release", null, ok, fail);

        public IEnumerator Keep(string animalId, string swapOutAnimalId, Action<SanctuaryActionResponse> ok, Action<string> fail) =>
            Post($"/sanctuary/animals/{animalId}/keep",
                string.IsNullOrEmpty(swapOutAnimalId) ? null : new KeepRequest { swapOutAnimalId = swapOutAnimalId }, ok, fail);

        public IEnumerator Equip(string itemId, Action<SanctuaryActionResponse> ok, Action<string> fail) =>
            Post($"/sanctuary/gear/{itemId}/equip", null, ok, fail);

        public IEnumerator UpgradeGear(string itemId, Action<SanctuaryActionResponse> ok, Action<string> fail) =>
            Post($"/sanctuary/gear/{itemId}/upgrade", null, ok, fail);

        public IEnumerator GetMissions(Action<MissionBoard> ok, Action<string> fail) =>
            Get("/sanctuary/missions", ok, fail);

        public IEnumerator StartDaily(string missionId, Action<StartMissionResponse> ok, Action<string> fail) =>
            Post($"/sanctuary/missions/daily/{Uri.EscapeDataString(missionId)}/start", null, ok, fail);

        public IEnumerator Claim(string runId, Action<ClaimResponse> ok, Action<string> fail) =>
            Post($"/sanctuary/missions/runs/{runId}/claim", null, ok, fail);

        // Development tools (the server only offers these in Development).
        public IEnumerator DevRescue(string speciesId, Action<SanctuaryState> ok, Action<string> fail) =>
            Post("/sanctuary/dev/rescue", new DevRescueRequest { speciesId = speciesId }, ok, fail);

        public IEnumerator DevGear(string gearId, Action<SanctuaryState> ok, Action<string> fail) =>
            Post("/sanctuary/dev/gear", new DevGearRequest { gearId = gearId }, ok, fail);

        // ---------- plumbing ----------

        private IEnumerator Get<T>(string path, Action<T> ok, Action<string> fail)
        {
            ApiResult result = default;
            yield return ApiClient.Get(path, _token(), r => result = r);
            Handle(result, ok, fail);
        }

        private IEnumerator Post<T>(string path, object body, Action<T> ok, Action<string> fail)
        {
            ApiResult result = default;
            yield return ApiClient.PostJson(path, body, _token(), r => result = r);
            Handle(result, ok, fail);
        }

        private void Handle<T>(ApiResult result, Action<T> ok, Action<string> fail)
        {
            if (result.IsSuccess)
            {
                T parsed;
                try
                {
                    parsed = result.Parse<T>();
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"Couldn't read the server's reply: {e.Message}");
                    fail?.Invoke("The sanctuary sent something unexpected. Please try again.");
                    return;
                }
                ok?.Invoke(parsed);
                return;
            }

            fail?.Invoke(Describe(result));
        }

        private string Describe(ApiResult result)
        {
            if (result.IsNetworkError) return "The sanctuary can't be reached. Please try again shortly.";
            if (result.StatusCode == 401)
            {
                SessionExpired?.Invoke();
                return "Your session ended. Please log in again.";
            }
            if (result.StatusCode == 409 || result.StatusCode == 400)
            {
                try
                {
                    var error = JsonUtility.FromJson<GameError>(result.Body);
                    if (error != null && !string.IsNullOrEmpty(error.message)) return error.message;
                }
                catch (Exception)
                {
                    // fall through to the generic message
                }
            }
            if (result.StatusCode == 404) return "That isn't available on this server.";
            return "Something went wrong on the server. Please try again.";
        }
    }
}
