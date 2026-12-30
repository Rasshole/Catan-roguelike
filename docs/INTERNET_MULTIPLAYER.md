# Internet multiplayer

Play online → **Create a game** signs in anonymously to Unity Gaming Services and creates a private Unity Lobby and an encrypted Unity Relay connection. Friends choose **Join with a code** and enter the six-character code shown by the host. Both Lobby codes and direct Relay join codes are accepted. No account, password or router setup is required.

If the internet services are unavailable, creating a game falls back to the local network and explains this in the lobby. **Create a local game (same Wi-Fi)** starts a local game directly. Joining also tries the local network.

The public Unity Cloud project ID is embedded in `ProjectSettings/ProjectSettings.asset` and as `RelayNetSession.DefaultProjectId`. An override can be supplied with the environment variable `CATAN_UNITY_PROJECT_ID`, or with a local `CatanRelay.json` file containing `{ "projectId": "..." }` in the current directory, the application directory or the user's home directory. The environment variable takes precedence. Restart the game after changing the project ID.

The host keeps the authoritative match, sends each player their own view, and sends a Lobby heartbeat every 15 seconds. A disconnected player can rejoin an ongoing match with the same code and client ID.

## Tests

`MatchNetRelayTests` uses an in-memory fake service. Set `CATAN_REAL_RELAY_TEST=1` to run the live PlayMode test `ColonistInternetV154Tests.RealRelay_CreateJoinStartReconnectAndLeave`; otherwise that test is skipped.
