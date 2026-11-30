namespace SEE.Tools.MeetingSecretary
{
    /// <summary>
    /// The states of the transcription of the local player's voice.
    /// </summary>
    public enum TranscriptionState
    {
        /// <summary>
        /// Nothing is transcribed.
        /// </summary>
        Off,

        /// <summary>
        /// The transcription is being turned on: the speech model is being
        /// downloaded or loaded. Nothing is transcribed yet.
        /// </summary>
        Starting,

        /// <summary>
        /// What the local player says in the voice chat is transcribed.
        /// </summary>
        On
    }
}
