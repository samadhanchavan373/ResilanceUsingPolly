namespace BulkHeadUsingPolly
{
    public class CircuitStateStore
    {
        public string State { get; private set; } = "Closed";

        public void SetOpen() => State = "Open";
        public void SetHalfOpen() => State = "Half-Open";
        public void SetClosed() => State = "Closed";
    }

}
