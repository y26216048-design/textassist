using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;

namespace TextAssist.Windows.Services;

public sealed class ClipboardService
{
	public sealed record Snapshot(DataObject Data, bool Empty);

	public Snapshot Capture()
	{
		try
		{
			IDataObject dataObject = Clipboard.GetDataObject();
			DataObject dataObject2 = new DataObject();
			if (dataObject == null)
			{
				return new Snapshot(dataObject2, Empty: true);
			}
			string[] formats = dataObject.GetFormats(autoConvert: false);
			foreach (string format in formats)
			{
				object obj = dataObject.GetData(format, autoConvert: false);
				if (obj is MemoryStream memoryStream)
				{
					obj = new MemoryStream(memoryStream.ToArray());
				}
				if (obj != null)
				{
					dataObject2.SetData(format, obj, autoConvert: false);
				}
			}
			return new Snapshot(dataObject2, dataObject2.GetFormats(autoConvert: false).Length == 0);
		}
		catch (Exception)
		{
			throw new InvalidOperationException("Не удалось сохранить буфер обмена. Закройте использующее его приложение и повторите.");
		}
	}

	public uint WriteText(string text)
	{
		DataObject dataObject = new DataObject();
		dataObject.SetText(text, TextDataFormat.UnicodeText);
		dataObject.SetData("CanIncludeInClipboardHistory", new MemoryStream(BitConverter.GetBytes(0)));
		dataObject.SetData("CanUploadToCloudClipboard", new MemoryStream(BitConverter.GetBytes(0)));
		Clipboard.SetDataObject(dataObject, copy: true);
		return NativeMethods.GetClipboardSequenceNumber();
	}

	public void Restore(Snapshot snapshot, uint expectedSequence)
	{
		if (NativeMethods.GetClipboardSequenceNumber() != expectedSequence)
		{
			return;
		}
		try
		{
			if (snapshot.Empty)
			{
				Clipboard.Clear();
			}
			else
			{
				Clipboard.SetDataObject(snapshot.Data, copy: true);
			}
		}
		catch (Exception)
		{
			throw new InvalidOperationException("Текст обработан, но Windows не дала восстановить буфер обмена.");
		}
	}

	public async Task<string> CopySelectionAsync(Func<Task> validate, nint sourceWindow)
	{
		Snapshot saved = Capture();
		string marker = "TextAssist-" + Guid.NewGuid().ToString("N");
		uint own = WriteText(marker);
		try
		{
			await validate();
			if (NativeMethods.GetForegroundWindow() != sourceWindow || NativeMethods.GetClipboardSequenceNumber() != own)
			{
				throw new InvalidOperationException("Фокус или буфер обмена изменился перед копированием.");
			}
			NativeMethods.Chord(67);
			for (int i = 0; i < 35; i++)
			{
				await Task.Delay(25);
				if (NativeMethods.GetClipboardSequenceNumber() != own)
				{
					await validate();
					own = NativeMethods.GetClipboardSequenceNumber();
					if (!Clipboard.ContainsText())
					{
						throw new InvalidOperationException("Выделение не содержит обычного текста.");
					}
					string text = Clipboard.GetText();
					if (!(text == marker))
					{
						return text;
					}
				}
			}
			throw new InvalidOperationException("Редактор не передал выделение. Возможно, UI Automation не поддерживается.");
		}
		finally
		{
			Restore(saved, own);
		}
	}
}
