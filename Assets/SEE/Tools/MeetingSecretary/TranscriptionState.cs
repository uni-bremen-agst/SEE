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
        /// The user gave up the start while the speech model was being loaded.
        /// Loading cannot be interrupted; the state becomes <see cref="Off"/>
        /// when it is over. Nothing is transcribed, and the transcription cannot
        /// be turned on again before.
        /// </summary>
        Stopping,

        /// <summary>
        /// What the local player says in the voice chat is transcribed.
        /// </summary>
        On
    }
}
