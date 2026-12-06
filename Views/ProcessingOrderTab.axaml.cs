using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using TtsStreamSupporter.ViewModels;

namespace TtsStreamSupporter.Views;

public partial class ProcessingOrderTab : UserControl
{
    private static readonly Cursor DraggingCursor = new(StandardCursorType.SizeNorthSouth);

    private ProcessingStepItemViewModel? _draggedItem;
    private Point _pressStartPoint;
    private bool _isDragging;

    public ProcessingOrderTab()
    {
        InitializeComponent();
    }

    private void OnStepsPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(StepsDragHost).Properties.IsLeftButtonPressed)
            return;

        if (e.Source is not Visual sourceVisual)
            return;

        // Не перехватываем клики по кнопкам стрелок и чекбоксам внутри карточки
        if (sourceVisual.FindAncestorOfType<Button>() != null ||
            sourceVisual.FindAncestorOfType<CheckBox>() != null)
        {
            return;
        }

        var stepItem = sourceVisual
            .GetSelfAndVisualAncestors()
            .OfType<StyledElement>()
            .Select(x => x.DataContext)
            .OfType<ProcessingStepItemViewModel>()
            .FirstOrDefault();

        if (stepItem == null || stepItem.IsLocked)
            return;

        _draggedItem = stepItem;
        _pressStartPoint = e.GetPosition(StepsDragHost);
        _isDragging = false;
    }

    private void OnStepsPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_draggedItem == null || DataContext is not ProcessingOrderTabViewModel vm)
            return;

        if (!e.GetCurrentPoint(StepsDragHost).Properties.IsLeftButtonPressed)
        {
            FinishDrag(e.Pointer, commit: _isDragging);
            return;
        }

        var pos = e.GetPosition(StepsDragHost);

        if (!_isDragging)
        {
            if (Math.Abs(pos.Y - _pressStartPoint.Y) < 4.0)
                return;

            _isDragging = true;
            _draggedItem.IsDragging = true;
            StepsDragHost.Cursor = DraggingCursor;
            e.Pointer.Capture(StepsDragHost);
        }

        int currentIdx = vm.PipelineSteps.IndexOf(_draggedItem);
        if (currentIdx < 0)
            return;

        // Проверяем пересечение середины соседнего верхнего блока (среди подвижных индексов 0..5)
        if (currentIdx > 0)
        {
            if (TryGetContainerMidY(currentIdx - 1, out double prevMidY) && pos.Y < prevMidY)
            {
                vm.MoveStepToIndex(_draggedItem, currentIdx - 1);
                return;
            }
        }

        // Проверяем пересечение середины соседнего нижнего блока (не ниже индекса 5, т.к. 6-й заблокирован)
        if (currentIdx < 5)
        {
            if (TryGetContainerMidY(currentIdx + 1, out double nextMidY) && pos.Y > nextMidY)
            {
                vm.MoveStepToIndex(_draggedItem, currentIdx + 1);
            }
        }
    }

    private void OnStepsPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_draggedItem != null)
        {
            FinishDrag(e.Pointer, commit: _isDragging);
        }
    }

    private void OnStepsPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (_draggedItem != null)
        {
            FinishDrag(pointerToRelease: null, commit: _isDragging);
        }
    }

    private bool TryGetContainerMidY(int index, out double midY)
    {
        midY = 0;
        var container = StepsItemsControl.ContainerFromIndex(index);
        if (container == null)
            return false;

        var topLeft = container.TranslatePoint(new Point(0, 0), StepsDragHost);
        if (topLeft == null)
            return false;

        midY = topLeft.Value.Y + container.Bounds.Height * 0.5;
        return true;
    }

    private void FinishDrag(IPointer? pointerToRelease, bool commit)
    {
        var item = _draggedItem;
        _draggedItem = null;
        _isDragging = false;

        if (item != null)
        {
            item.IsDragging = false;
        }

        StepsDragHost.Cursor = Cursor.Default;

        if (pointerToRelease != null && ReferenceEquals(pointerToRelease.Captured, StepsDragHost))
        {
            pointerToRelease.Capture(null);
        }

        if (commit && DataContext is ProcessingOrderTabViewModel vm)
        {
            vm.CommitDraggedOrder();
        }
    }
}
