// LethalSemei: shares note finds between players (Mirror). Lives on the scene's "Notes" object next to NoteSystem,
// which needs a NetworkIdentity. Any client may call the command (requiresAuthority = false);
// the server re-broadcasts, and late joiners get the full list on spawn through the SyncList.
using Mirror;
using UnityEngine;

namespace LethalSemei.Notes
{
    public class NoteNetworkRelay : NetworkBehaviour
    {
        readonly SyncList<string> foundIds = new SyncList<string>();
        readonly SyncList<string> foundBy = new SyncList<string>();

        // Mirror keeps scene objects with a NetworkIdentity disabled until the server spawns them,
        // so offline the relay is inactive and NoteSystem falls back to the local journal.
        public bool IsOnline => isActiveAndEnabled && (NetworkClient.active || NetworkServer.active);

        public override void OnStartClient()
        {
            // late join: replay what the team already found
            for (int i = 0; i < foundIds.Count; i++) NoteJournal.MarkFound(foundIds[i], i < foundBy.Count ? foundBy[i] : "");
        }

        public void Share(string noteId)
        {
            if (NetworkServer.active) ServerFound(noteId, LocalName());
            else CmdFound(noteId, LocalName());
        }

        [Command(requiresAuthority = false)]
        void CmdFound(string noteId, string finder) => ServerFound(noteId, finder);

        [Server]
        void ServerFound(string noteId, string finder)
        {
            if (string.IsNullOrEmpty(noteId) || foundIds.Contains(noteId)) return;
            foundIds.Add(noteId); foundBy.Add(finder);
            RpcFound(noteId, finder);
        }

        [ClientRpc]
        void RpcFound(string noteId, string finder)
        {
            string me = LocalName();
            NoteJournal.MarkFound(noteId, finder == me ? "" : finder);
        }

        static string LocalName()
        {
            var id = NetworkClient.localPlayer;
            if (id == null) return "Игрок";
            return string.IsNullOrEmpty(id.gameObject.name) || id.gameObject.name.Contains("Clone") ? $"Игрок {id.netId}" : id.gameObject.name;
        }
    }
}
