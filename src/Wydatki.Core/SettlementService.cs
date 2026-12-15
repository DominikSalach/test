using System.Globalization;

namespace Wydatki;

public sealed class SettlementService(ExpenseData data)
{
    public string AddResident(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        name = name.Trim();
        if (name.Contains(';') || name.Contains('='))
            throw new ArgumentException("Nazwa domownika nie może zawierać ; ani =.");
        var existing = data.Residents.FirstOrDefault(resident => resident.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) return existing;
        data.Residents.Add(name);
        return name;
    }

    private string Resident(string name) => data.Residents.FirstOrDefault(resident =>
        resident.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException($"Nieznany domownik: {name}. Dodaj go w ustawieniach.");

    public void Assign(IReadOnlyList<int> numbers, string payer, string? weights = null)
    {
        if (numbers.Count == 0) throw new ArgumentException("Wybierz co najmniej jedną transakcję.");
        if (numbers.Any(number => number < 1 || number > data.Transactions.Count))
            throw new ArgumentException("Nieprawidłowy numer transakcji. Odśwież listę.");
        if (numbers.Any(number => data.Transactions[number - 1].Amount >= 0))
            throw new ArgumentException("Przypisywać można tylko wydatki (ujemne kwoty).");
        payer = Resident(payer);
        var shares = new List<HouseholdShare>();
        if (string.IsNullOrWhiteSpace(weights))
            shares.AddRange(data.Residents.Select(resident => new HouseholdShare(resident, 1m)));
        else
        {
            foreach (var entry in weights.Split(';'))
            {
                var parts = entry.Split('=');
                if (parts.Length > 2 || string.IsNullOrWhiteSpace(parts[0]))
                    throw new ArgumentException("Podział: Anna=2;Bartek=1 lub Anna;Bartek.");
                var resident = Resident(parts[0]);
                var weight = parts.Length == 1 ? 1m : ExpenseService.ParseAmount(parts[1]);
                if (weight <= 0) throw new ArgumentException("Wagi muszą być dodatnie.");
                if (shares.Any(share => share.Resident == resident))
                    throw new ArgumentException("Domownik występuje w podziale więcej niż raz.");
                shares.Add(new HouseholdShare(resident, weight));
            }
        }
        _ = shares.Sum(share => share.Weight);
        foreach (var number in numbers.Distinct())
            data.Transactions[number - 1] = data.Transactions[number - 1] with { Payer = payer, Shares = [.. shares] };
    }

    public SettlementResult Settle(int year, int month)
    {
        _ = new DateOnly(year, month, 1);
        var paid = data.Residents.ToDictionary(resident => resident, _ => 0m, StringComparer.OrdinalIgnoreCase);
        var owed = data.Residents.ToDictionary(resident => resident, _ => 0m, StringComparer.OrdinalIgnoreCase);
        var skippedCount = 0;
        var skippedAmount = 0m;
        foreach (var transaction in data.Transactions.Where(transaction =>
            transaction.Date.Year == year && transaction.Date.Month == month && transaction.Amount < 0))
        {
            if (!data.ExchangeRates.TryGetValue(transaction.Currency, out var rate))
                throw new InvalidDataException($"Brak kursu waluty {transaction.Currency}. Ustaw go w ustawieniach lub poleceniem rate.");
            var amount = decimal.Round(-transaction.Amount * rate, 2, MidpointRounding.AwayFromZero);
            if (string.IsNullOrWhiteSpace(transaction.Payer) || transaction.Shares is not { Count: > 0 })
            {
                skippedCount++;
                skippedAmount += amount;
                continue;
            }
            paid[transaction.Payer] += amount;
            var totalWeight = transaction.Shares.Sum(share => share.Weight);
            var allocations = transaction.Shares.Select(share =>
            {
                var exact = amount * (share.Weight / totalWeight);
                var floor = decimal.Floor(exact * 100m) / 100m;
                return (share.Resident, Floor: floor, Remainder: exact - floor);
            }).OrderByDescending(allocation => allocation.Remainder)
                .ThenBy(allocation => data.Residents.FindIndex(resident => resident.Equals(allocation.Resident, StringComparison.OrdinalIgnoreCase)))
                .ToList();
            var remaining = decimal.ToInt32((amount - allocations.Sum(allocation => allocation.Floor)) * 100m);
            for (var index = 0; index < allocations.Count; index++)
                owed[allocations[index].Resident] += allocations[index].Floor + (index < remaining ? 0.01m : 0m);
        }
        var residents = data.Residents.Select(resident => new ResidentBalance(resident, paid[resident], owed[resident])).ToList();
        var active = residents.Where(resident => resident.Balance != 0).ToList();
        var memo = new Dictionary<string, List<SettlementTransfer>>();
        var transfers = MinimumTransfers(active.Select(resident => resident.Resident).ToArray(),
            active.Select(resident => resident.Balance).ToArray(), memo);
        return new SettlementResult(residents, transfers, skippedCount, skippedAmount);
    }

    private static List<SettlementTransfer> MinimumTransfers(string[] names, decimal[] balances,
        Dictionary<string, List<SettlementTransfer>> memo)
    {
        var key = string.Join(';', balances.Select(balance => balance.ToString(CultureInfo.InvariantCulture)));
        if (memo.TryGetValue(key, out var cached)) return cached;
        var lowerBound = Math.Max(balances.Count(balance => balance < 0), balances.Count(balance => balance > 0));
        if (lowerBound == 0) return [];
        List<SettlementTransfer>? best = null;
        for (var debtor = 0; debtor < balances.Length; debtor++)
        {
            if (balances[debtor] >= 0) continue;
            for (var creditor = 0; creditor < balances.Length; creditor++)
            {
                if (balances[creditor] <= 0) continue;
                var amount = Math.Min(-balances[debtor], balances[creditor]);
                balances[debtor] += amount;
                balances[creditor] -= amount;
                var tail = MinimumTransfers(names, balances, memo);
                balances[debtor] -= amount;
                balances[creditor] += amount;
                if (best is null || tail.Count + 1 < best.Count)
                    best = [new SettlementTransfer(names[debtor], names[creditor], amount), .. tail];
                if (best.Count == lowerBound)
                {
                    memo[key] = best;
                    return best;
                }
            }
        }
        memo[key] = best!;
        return best!;
    }
}
