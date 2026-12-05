using System.Windows;
using System.Windows.Controls;
using DesktopHookService.Services;

namespace DesktopHookService;

// Flashcards (flip and self-grade) and a multiple-choice quiz over one deck.
public sealed class StudyWindow : Window
{
    private readonly List<StudyCard> _cards;
    private readonly StackPanel _body = new() { Margin = new Thickness(24) };
    private readonly List<StudyCard> _missed = new();
    private List<StudyCard> _round = new();
    private int _index, _score;
    private bool _quiz;

    public StudyWindow(List<StudyCard> cards)
    {
        _cards = cards;
        Title = "Study";
        Width = 620;
        Height = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "WindowBg");
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _body };
        ShowMenu();
    }

    private void ShowMenu()
    {
        _body.Children.Clear();
        AddText($"{_cards.Count} cards", 22);
        AddButton("Flashcards", () => Start(quiz: false, _cards));
        var quizCards = _cards.Where(c => c.Wrong.Count > 0).ToList();
        if (quizCards.Count > 0) AddButton($"Quiz ({quizCards.Count} questions)", () => Start(quiz: true, quizCards));
    }

    private void Start(bool quiz, List<StudyCard> cards)
    {
        _quiz = quiz;
        _round = cards.OrderBy(_ => Random.Shared.Next()).ToList();
        _missed.Clear();
        _index = _score = 0;
        ShowCard();
    }

    private void ShowCard()
    {
        _body.Children.Clear();
        if (_index >= _round.Count) { ShowResult(); return; }
        var card = _round[_index];
        AddText($"{_index + 1} / {_round.Count}", 12);
        AddText(card.Question, 19);
        if (_quiz) ShowChoices(card);
        else
        {
            Button reveal = null!;
            reveal = AddButton("Show answer", () =>
            {
                _body.Children.Remove(reveal);
                AddText(card.Answer, 16);
                AddButton("I knew it", () => Next(card, knew: true));
                AddButton("Still learning", () => Next(card, knew: false));
            });
        }
        AddButton("Back to menu", ShowMenu);
    }

    private void ShowChoices(StudyCard card)
    {
        var choices = new StackPanel();
        var feedback = new StackPanel();
        foreach (string choice in card.Wrong.Append(card.Answer).OrderBy(_ => Random.Shared.Next()))
        {
            var button = Styled(choice);
            button.Click += (_, _) =>
            {
                choices.IsEnabled = false; // one answer per question
                bool right = choice == card.Answer;
                feedback.Children.Add(Text(right ? "Correct." : "Not quite. Answer: " + card.Answer, 15));
                var next = Styled("Next");
                next.Click += (_, _) => Next(card, right);
                feedback.Children.Add(next);
            };
            choices.Children.Add(button);
        }
        _body.Children.Add(choices);
        _body.Children.Add(feedback);
    }

    private void Next(StudyCard card, bool knew)
    {
        if (knew) _score++;
        else _missed.Add(card);
        _index++;
        ShowCard();
    }

    private void ShowResult()
    {
        AddText($"{_score} of {_round.Count} {(_quiz ? "correct" : "known")}", 22);
        if (_missed.Count > 0)
        {
            var again = _missed.ToList();
            AddButton($"Repeat the {again.Count} missed", () => Start(_quiz, again));
        }
        AddButton("Back to menu", ShowMenu);
    }

    private static TextBlock Text(string text, double size)
    {
        var block = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14) };
        block.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        return block;
    }

    private void AddText(string text, double size) => _body.Children.Add(Text(text, size));

    private static Button Styled(string text)
    {
        var button = new Button
        {
            Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
            Margin = new Thickness(0, 0, 0, 8),
        };
        button.SetResourceReference(StyleProperty, "FlatButton");
        return button;
    }

    private Button AddButton(string text, Action click)
    {
        var button = Styled(text);
        button.Click += (_, _) => click();
        _body.Children.Add(button);
        return button;
    }
}