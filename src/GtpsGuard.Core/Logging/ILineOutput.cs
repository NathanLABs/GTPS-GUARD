namespace GtpsGuard.Logging;

public interface ILineOutput
{
    void WriteLine(string line);

    void Flush();

    void Close();
}
