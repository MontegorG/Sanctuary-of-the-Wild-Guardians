using UnityEngine;
using TwitchSDK;
using TwitchSDK.Interop;
public class AuthManager : MonoBehaviour
{
	GameTask<AuthenticationInfo> AuthInfoTask;
	GameTask<AuthState> curAuthState;
	private bool authenticating;

    void start()
	{
		authenticating = false;
		UpdateAuthState();
	}
	
	public bool UpdateAuthState()
	{
		curAuthState = Twitch.API.GetAuthState();
		if(curAuthState.MaybeResult.Status == AuthStatus.LoggedIn)
		{
            authenticating = false;
            return true;
		}
		if (curAuthState.MaybeResult.Status == AuthStatus.LoggedOut)
		{
			GetAuthInformation();
        }
		if (curAuthState.MaybeResult.Status == AuthStatus.WaitingForCode)
		{
            var UserAuthInfo = AuthInfoTask.MaybeResult;
			if (UserAuthInfo != null && !authenticating)
			{
				authenticating = true;
				Application.OpenURL(UserAuthInfo.Uri);
            }
		}
		return false;
	}

	// Triggered by something external, like a login button on a options menu screen
	public void GetAuthInformation()
	{
	  // Check to see if the user is currently logged in or not.
		if (AuthInfoTask == null)
		{
			var scopes = TwitchOAuthScope.Bits.Read.Scope + " " + TwitchOAuthScope.Channel.ManageBroadcast.Scope + " " + TwitchOAuthScope.Channel.ManagePolls.Scope;
			TwitchOAuthScope tscopes = new TwitchOAuthScope(scopes);
			AuthInfoTask = Twitch.API.GetAuthenticationInfo(tscopes);
        }
	}
}