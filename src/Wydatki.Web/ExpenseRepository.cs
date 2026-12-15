namespace Wydatki.Web;

public sealed class ExpenseRepository(string path)
{
    private readonly object gate = new();
    private readonly JsonStore store = new();

    public ExpenseData Read()
    {
        lock (gate)
        {
            return store.Load(path);
        }
    }

    public TResult Update<TResult>(Func<ExpenseData, TResult> change)
    {
        lock (gate)
        {
            var data = store.Load(path);
            var result = change(data);
            store.Save(path, data);
            return result;
        }
    }
}
