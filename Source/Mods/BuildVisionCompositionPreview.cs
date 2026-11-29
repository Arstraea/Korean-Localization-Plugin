using System;
using System.Reflection;
using Arstraea.KoreanPatch.Input;
using HarmonyLib;
using VRageMath;
using VRage.Utils;

namespace Arstraea.KoreanPatch.Mods
{
    // 조합 중 크기 측정과 글자·커서 그리기는 같은 Rich HUD 미리보기 보드를 사용한다.
    // 원본 편집 보드와 커서 인덱스는 저장·선택·복사를 위해 보존한다.
    //
    // Measure and draw preedit and the caret using the same preview board. Preserve the
    // original editable board and caret index for saving, selection and copying.
    internal sealed class BuildVisionCompositionPreview
    {
        private const string PatchId = "Arstraea.KoreanPatch.BuildVisionInput.Preview";
        private static BuildVisionCompositionPreview current;
        private readonly PropertyInfo textBoard, caretIndex, format, textOffset, autoResize, textSize, unpaddedSize;
        private readonly FieldInfo caret, caretBoard, drawAction;
        private readonly MethodInfo getText, copyText, setText, insert, getOffset, getIndex, moveToChar;
        private readonly PropertyInfo[] viewport;
        private readonly Type boardType;
        private readonly Harmony patch;
        private object editor, source, preview, previousFormat, previewCaret;
        private Action<BoundingBox2, BoundingBox2, MatrixD[]> draw;
        private string previousText, previousComposition;
        private Vector2I previousAnchor;
        private Vector2I visualCaretIndex;
        private Vector2 previousSourceOffset;
        private bool failed;

        private struct CaretDrawState
        {
            internal BuildVisionCompositionPreview Renderer;
            internal object Board;
            internal Vector2I Index;
        }

        private BuildVisionCompositionPreview(Assembly assembly, Type box)
        {
            boardType = assembly.GetType("RichHudFramework.UI.Rendering.Client.TextBoard", true);
            Type label = assembly.GetType("RichHudFramework.UI.Label", true);
            textBoard = AccessTools.Property(box, "TextBoard") ?? throw new MissingMemberException(box.FullName, "TextBoard");
            unpaddedSize = AccessTools.Property(label, "UnpaddedSize");
            if (unpaddedSize?.PropertyType != typeof(Vector2) || !unpaddedSize.CanWrite)
                throw new MissingMemberException(label.FullName, "UnpaddedSize");
            textSize = AccessTools.Property(boardType, "TextSize");
            if (textSize?.PropertyType != typeof(Vector2) || !textSize.CanRead)
                throw new MissingMemberException(boardType.FullName, "TextSize");
            autoResize = RequireProperty("AutoResize");
            caret = AccessTools.Field(box, "caret") ?? throw new MissingFieldException(box.FullName, "caret");
            caretIndex = AccessTools.Property(caret.FieldType, "CaretIndex");
            if (caretIndex?.PropertyType != typeof(Vector2I) || !caretIndex.CanWrite)
                throw new MissingMemberException(caret.FieldType.FullName, "CaretIndex");
            caretBoard = AccessTools.Field(caret.FieldType, "text");
            if (caretBoard == null || !caretBoard.FieldType.IsAssignableFrom(boardType))
                throw new MissingFieldException(caret.FieldType.FullName, "text");
            getOffset = ProcessorAccess.RequireMethod(caret.FieldType, "GetOffsetFromIndex", typeof(int), typeof(Vector2I));
            getIndex = ProcessorAccess.RequireMethod(caret.FieldType, "GetIndexFromOffset", typeof(Vector2I), typeof(int));
            format = RequireProperty("Format");
            textOffset = RequireProperty("TextOffset");
            moveToChar = ProcessorAccess.RequireMethod(boardType, "MoveToChar", typeof(void), typeof(Vector2I));
            drawAction = AccessTools.Field(boardType, "DrawAction");
            if (drawAction?.FieldType != typeof(Action<BoundingBox2, BoundingBox2, MatrixD[]>))
                throw new MissingFieldException(boardType.FullName, "DrawAction");
            getText = AccessTools.Method(boardType, "GetText", Type.EmptyTypes)
                ?? throw new MissingMethodException(boardType.FullName, "GetText");
            copyText = AccessTools.Method(getText.ReturnType, "GetCopy", Type.EmptyTypes)
                ?? throw new MissingMethodException(getText.ReturnType.FullName, "GetCopy");
            setText = AccessTools.Method(boardType, "SetText", new[] { getText.ReturnType })
                ?? throw new MissingMethodException(boardType.FullName, "SetText");
            insert = AccessTools.Method(boardType, "Insert",
                new[] { typeof(string), typeof(Vector2I), typeof(Nullable<>).MakeGenericType(format.PropertyType) })
                ?? throw new MissingMethodException(boardType.FullName, "Insert");
            viewport = Array.ConvertAll(new[] { "BuilderMode", "LineWrapWidth", "Scale", "VertCenterText",
                "AutoResize", "FixedSize" }, RequireProperty);
            var hooks = new PatchTransaction(PatchId);
            hooks.Add(ProcessorAccess.RequireMethod(label, "Measure", typeof(void)),
                postfix: new HarmonyMethod(typeof(BuildVisionCompositionPreview), nameof(Measure)));
            hooks.Add(ProcessorAccess.RequireMethod(boardType, "Draw", typeof(void),
                    typeof(BoundingBox2), typeof(BoundingBox2), typeof(MatrixD[])),
                prefix: new HarmonyMethod(typeof(BuildVisionCompositionPreview), nameof(Draw)));
            hooks.Add(ProcessorAccess.RequireMethod(caret.FieldType, "Draw", typeof(void)),
                prefix: new HarmonyMethod(typeof(BuildVisionCompositionPreview), nameof(BeforeCaretDraw)),
                finalizer: new HarmonyMethod(typeof(BuildVisionCompositionPreview), nameof(AfterCaretDraw)));
            patch = hooks.Apply();
        }

        private PropertyInfo RequireProperty(string name)
        {
            PropertyInfo property = AccessTools.Property(boardType, name);
            if (property == null || !property.CanRead || !property.CanWrite)
                throw new MissingMemberException(boardType.FullName, name);
            return property;
        }

        internal static void Install(Assembly assembly, Type box)
        {
            try { current = new BuildVisionCompositionPreview(assembly, box); }
            catch (Exception error) { Report(error); }
        }

        private static void Measure(object __instance)
        {
            BuildVisionCompositionPreview renderer = current;
            if (renderer == null || renderer.failed || !BuildVisionInput.TryGetPreview(out object box, out string text)
                || !ReferenceEquals(box, __instance)) return;
            try
            {
                renderer.SelectEditor(box);
                if (!(bool)renderer.autoResize.GetValue(renderer.source)) return;
                // Rich HUD는 측정된 라벨의 가운데를 기준으로 글자를 그린다.
                // 확정된 글자만 재면 더 긴 미리보기가 왼쪽으로 밀려 잘린다.
                //
                // Rich HUD centers the board inside the measured label. Measuring only
                // committed text shifts the longer preview left into the clip edge.
                renderer.PreparePreview(text);
                renderer.unpaddedSize.SetValue(box, renderer.textSize.GetValue(renderer.preview));
            }
            catch (Exception error) { renderer.Disable(error); }
        }

        private static bool Draw(object __instance, BoundingBox2 __0, BoundingBox2 __1, MatrixD[] __2)
        {
            BuildVisionCompositionPreview renderer = current;
            if (renderer == null || renderer.failed || !BuildVisionInput.TryGetPreview(out object box, out string text))
                return true;
            try
            {
                renderer.SelectEditor(box);
                if (!ReferenceEquals(renderer.source, __instance)) return true;
                renderer.PreparePreview(text);
                renderer.draw(__0, __1, __2);
                return false;
            }
            catch (Exception error)
            {
                renderer.Disable(error);
                return true;
            }
        }

        private static void BeforeCaretDraw(object __instance, out CaretDrawState __state)
        {
            __state = default;
            BuildVisionCompositionPreview renderer = current;
            if (renderer == null || renderer.failed || !BuildVisionInput.TryGetPreview(out object box, out string text))
                return;
            try
            {
                renderer.SelectEditor(box);
                if (!ReferenceEquals(renderer.previewCaret, __instance)) return;
                renderer.PreparePreview(text);
                __state = new CaretDrawState
                {
                    Renderer = renderer,
                    Board = renderer.caretBoard.GetValue(__instance),
                    Index = (Vector2I)renderer.caretIndex.GetValue(__instance)
                };
                renderer.caretBoard.SetValue(__instance, renderer.preview);
                renderer.caretIndex.SetValue(__instance, renderer.visualCaretIndex);
            }
            catch (Exception error)
            {
                AfterCaretDraw(__instance, __state);
                __state = default;
                renderer.Disable(error);
            }
        }

        private static void AfterCaretDraw(object __instance, CaretDrawState __state)
        {
            if (__state.Renderer == null) return;
            __state.Renderer.caretBoard.SetValue(__instance, __state.Board);
            __state.Renderer.caretIndex.SetValue(__instance, __state.Index);
        }

        private void SelectEditor(object box)
        {
            if (ReferenceEquals(editor, box)) return;
            editor = box;
            source = textBoard.GetValue(box);
            previewCaret = caret.GetValue(box);
            previousText = null;
        }

        private void PreparePreview(string composition)
        {
            if (preview == null)
            {
                preview = Activator.CreateInstance(boardType);
                draw = (Action<BoundingBox2, BoundingBox2, MatrixD[]>)drawAction.GetValue(preview);
            }
            bool viewportChanged = false;
            foreach (PropertyInfo property in viewport)
            {
                object value = property.GetValue(source);
                if (Equals(value, property.GetValue(preview))) continue;
                property.SetValue(preview, value);
                viewportChanged = true;
            }
            var anchor = (Vector2I)caretIndex.GetValue(previewCaret) + new Vector2I(0, 1);
            string text = source.ToString();
            object glyph = format.GetValue(source);
            bool textChanged = composition != previousComposition || text != previousText
                || anchor != previousAnchor || !Equals(glyph, previousFormat);
            if (textChanged)
            {
                format.SetValue(preview, glyph);
                object snapshot = copyText.Invoke(getText.Invoke(source, null), null);
                setText.Invoke(preview, new[] { snapshot });
                insert.Invoke(preview, new object[] { composition, anchor, null });

                // 줄바꿈이 달라져도 조합 뒤의 커서를 찾도록 전체 문자 위치를 변환한다.
                //
                // Resolve the composition end by character offset across changed wraps.
                int endOffset = (int)getOffset.Invoke(previewCaret, new object[] { anchor }) + composition.Length - 1;
                object originalBoard = caretBoard.GetValue(previewCaret);
                try
                {
                    caretBoard.SetValue(previewCaret, preview);
                    visualCaretIndex = (Vector2I)getIndex.Invoke(previewCaret, new object[] { endOffset });
                }
                finally { caretBoard.SetValue(previewCaret, originalBoard); }

                previousText = text;
                previousComposition = composition;
                previousAnchor = anchor;
                previousFormat = glyph;
            }
            var originalOffset = (Vector2)textOffset.GetValue(source);
            if (textChanged || viewportChanged || originalOffset != previousSourceOffset)
            {
                textOffset.SetValue(preview, originalOffset);
                moveToChar.Invoke(preview, new object[] { visualCaretIndex });
                previousSourceOffset = originalOffset;
            }
        }

        private void Disable(Exception error)
        {
            failed = true;
            Clear();
            Report(error);
        }

        internal static void Clear()
        {
            var renderer = current;
            if (renderer == null) return;
            renderer.editor = renderer.source = renderer.preview = renderer.previousFormat = renderer.previewCaret = null;
            renderer.previousText = renderer.previousComposition = null;
            renderer.draw = null;
        }

        internal static void Reset()
        {
            var renderer = current;
            current = null;
            renderer?.patch.UnpatchAll(PatchId);
        }

        private static void Report(Exception error) =>
            MyLog.Default?.WriteLine("[Arstraea.KoreanPatch] Build Vision composition preview unavailable: " + error.GetBaseException().Message);
    }
}
