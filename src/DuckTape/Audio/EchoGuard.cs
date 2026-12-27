// DuckTape: приглушает музыку, когда в голосовом чате говорят.
// Copyright (C) 2026 Hoovsky
// SPDX-License-Identifier: GPL-3.0-or-later
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with this program. If not, see <https://www.gnu.org/licenses/>.

using System;

namespace DuckTape.Audio;

/// <summary>
/// Оценка эха на одном тике: порог сигнала, признак зацикленного приглушения и зеркало музыки.
/// <see cref="SourceIsEcho"/> означает, что текущий пик источника целиком объясняется эхом
/// и его не нужно показывать в звукограмме как голос.
/// </summary>
public readonly record struct EchoReading(
    double GatePeak, bool EchoDetected, double MirrorGatePeak, bool MirrorsTarget, bool SourceIsEcho);

/// <summary>
/// Отделяет эхо музыки в сессии голосового приложения от настоящей речи. Чистая логика без COM
/// и таймеров, чтобы сценарии проверялись на синтетических последовательностях.
///
/// Голосовые приложения (Discord, Telegram, TeamSpeak, Zoom и др.) могут возвращать ослабленный
/// системный звук в свою аудиосессию. Пик такого эха пропорционален пику музыки: пока она играет,
/// сессия голосового приложения показывает 10–50% пика цели, а на паузе ноль. Без поправки этот
/// фон проходит обычный порог и музыка приглушается сама от себя.
///
/// Защиты:
///  1) фон от целей: ожидаемое эхо = пик цели × коэффициент (настройка <c>EchoLeakPercent</c>).
///     Сигнал источника должен быть заметно выше фона, иначе это не голос;
///  2) проверка при duck: если после начала приглушения пик источника просел вместе с пиком цели
///     и остаётся в полосе ожидаемого эха, приглушение держится только эхом, и движок его отпускает;
///  3) эхо, которое не проседает: некоторые приложения возвращают в свою сессию звук до регулировки
///     громкости. Тогда источник остаётся на уровне эха, хотя цель уже приглушена. Если ещё до duck
///     источник был в полосе эха музыки и не поднялся выше неё, это тоже петля, а не голос.
/// </summary>
public sealed class EchoGuard
{
    /// <summary>Сколько держится пик цели после затухания, мс. Короткий хвост сглаживает такты музыки.</summary>
    public const double TargetReleaseMs = 150;

    /// <summary>Сколько держится пик источника при проверке просадки, мс.</summary>
    public const double SourceReleaseMs = 200;

    /// <summary>Насколько сигнал источника должен превышать ожидаемое эхо, чтобы считаться голосом.</summary>
    public const double Headroom = 1.2;

    /// <summary>Допуск отношения источник/цель при проверке, что сигнал является эхом.</summary>
    public const double EchoRatioTolerance = 1.25;

    /// <summary>Цель должна просесть хотя бы до этой доли прежнего пика, чтобы проверять эхо.</summary>
    public const double DuckDropFactor = 0.9;

    /// <summary>Сколько эхо должно идти пропорционально цели, прежде чем считать это петлёй, мс.</summary>
    public const double EchoReleaseMs = 1000;

    /// <summary>Медленное затухание запомненного уровня музыки: эхо может не успевать за duck.</summary>
    public const double MusicReleaseMs = 1500;

    /// <summary>Допуск полосы эха, снятой до начала приглушения.</summary>
    public const double EchoBandFactor = 1.35;

    /// <summary>Приглушение меньше этой доли ещё не началось.</summary>
    public const double DuckThreshold = 0.05;

    /// <summary>Сколько источник должен выглядеть копией музыки, чтобы считать его зеркалом.</summary>
    public const double MirrorEqHoldMs = 150;

    /// <summary>Сколько должно держаться стабильное отношение источник/музыка для зеркала.</summary>
    public const double MirrorRatioHoldMs = 600;

    /// <summary>Допуск «источник почти равен музыке» для быстрого зеркала.</summary>
    public const double MirrorEqTolerance = 0.08;

    /// <summary>Допуск стабильности отношения источник/музыка.</summary>
    public const double MirrorRatioTolerance = 0.18;

    /// <summary>Отношение источник/музыка вне этих границ не считается эхом.</summary>
    public const double MirrorMinRatio = 0.05;
    public const double MirrorMaxRatio = 3.0;

    private const double MinTargetPeak = 0.02;
    private const double MinSourcePeak = 0.01;
    private const double AudiblePeak = 0.005;
    private const double EchoBandFloor = 0.01;

    private double _targetEnvelope;
    private double _sourceEnvelope;
    private double _musicEnvelope;
    private DateTime? _lastAt;
    private bool _ducking;
    private double _preDuckTarget;
    private double _preDuckSource;
    private bool _preDuckSourceInEchoBand;
    private double _echoMs;
    private double _mirrorEqMs;
    private double _mirrorRatioMs;
    private double _mirrorRatio;
    private double _mirrorTargetMin;
    private double _mirrorTargetMax;

    /// <summary>Сглаженный пик цели. Для диагностики и тестов.</summary>
    public double TargetEnvelope => _targetEnvelope;

    /// <summary>Сглаженный пик источника. Для диагностики и тестов.</summary>
    public double SourceEnvelope => _sourceEnvelope;

    /// <summary>Сколько миллисекунд подряд сигнал выглядит как эхо под приглушением.</summary>
    public double EchoMs => _echoMs;

    public void Reset()
    {
        _targetEnvelope = 0;
        _sourceEnvelope = 0;
        _musicEnvelope = 0;
        _lastAt = null;
        _ducking = false;
        _preDuckTarget = 0;
        _preDuckSource = 0;
        _preDuckSourceInEchoBand = false;
        _echoMs = 0;
        _mirrorEqMs = 0;
        _mirrorRatioMs = 0;
        _mirrorRatio = 0;
        _mirrorTargetMin = 0;
        _mirrorTargetMax = 0;
    }

    /// <summary>
    /// Принимает пики источника и активных целей. Возвращает порог, ниже которого сигнал источника
    /// считается эхом/фоном, и признак того, что текущее приглушение держится только эхом.
    /// </summary>
    public EchoReading Update(double sourcePeak, double targetPeak, double duckAmount, DateTime now, int leakPercent)
    {
        var dtMs = _lastAt.HasValue ? (now - _lastAt.Value).TotalMilliseconds : 50;
        if (dtMs < 0 || dtMs > 2000) dtMs = 50;
        _lastAt = now;

        // Прежние значения нужны, чтобы заметить просадку после начала duck: аудиометр
        // успевает показать новую громкость уже на следующем тике.
        var previousTarget = _targetEnvelope;
        var previousSource = _sourceEnvelope;

        sourcePeak = Math.Clamp(sourcePeak, 0, 1);
        targetPeak = Math.Clamp(targetPeak, 0, 1);
        _targetEnvelope = Follow(_targetEnvelope, targetPeak, dtMs, TargetReleaseMs);
        _sourceEnvelope = Follow(_sourceEnvelope, sourcePeak, dtMs, SourceReleaseMs);
        _musicEnvelope = Follow(_musicEnvelope, targetPeak, dtMs, MusicReleaseMs);

        var leak = Math.Clamp(leakPercent, 0, 100) / 100.0;
        var expectedEcho = _targetEnvelope * leak;
        var gatePeak = Math.Min(1.0, expectedEcho * Headroom);
        var mirrorsTarget = UpdateMirror(dtMs);
        var mirrorGatePeak = mirrorsTarget
            ? Math.Min(1.0, _mirrorRatio * _musicEnvelope * Headroom + EchoBandFloor)
            : 0;

        if (duckAmount <= DuckThreshold)
        {
            _ducking = false;
            _echoMs = 0;
            var sourceIsEcho = sourcePeak <= gatePeak ||
                               mirrorsTarget && sourcePeak <= mirrorGatePeak;
            return new EchoReading(gatePeak, false, mirrorGatePeak, mirrorsTarget, sourceIsEcho);
        }

        if (!_ducking)
        {
            _ducking = true;
            // Запоминаем музыку до duck: у части приложений эхо не успевает просесть вместе
            // с громкостью цели, и тогда сравнивать его с текущим (уже тихим) пиком нельзя.
            _preDuckTarget = targetPeak >= MinTargetPeak ? Math.Max(previousTarget, _musicEnvelope) : previousTarget;
            _preDuckSource = previousSource;
            var preDuckEcho = _preDuckTarget * leak;
            _preDuckSourceInEchoBand = _preDuckTarget >= MinTargetPeak &&
                                       _preDuckSource >= MinSourcePeak &&
                                       _preDuckSource <= preDuckEcho * EchoBandFactor + EchoBandFloor;
            _echoMs = 0;
        }

        var targetDropped = _preDuckTarget >= MinTargetPeak &&
                            _targetEnvelope <= _preDuckTarget * DuckDropFactor;
        var sourceDropped = _preDuckSource >= MinSourcePeak &&
                            _sourceEnvelope <= _preDuckSource * DuckDropFactor;
        // Тишина между фразами не считается эхом: её должен держать TalkHold. Эхом является слышимый
        // остаток музыки, пропорциональный текущему (уже приглушённому) пику цели.
        var audible = _sourceEnvelope >= AudiblePeak;
        var proportional = _sourceEnvelope > 0 &&
                           _sourceEnvelope <= expectedEcho * EchoRatioTolerance + 0.005;
        // Эхо до регулировки громкости: источник ещё до duck был в полосе музыки и остаётся
        // в полосе, снятой до приглушения. Если он поднялся выше, это уже голос.
        var preDuckEchoBand = _preDuckTarget * leak * EchoBandFactor + EchoBandFloor;
        var staysInMusicEcho = _preDuckSourceInEchoBand &&
                               _sourceEnvelope > 0 &&
                               _sourceEnvelope <= preDuckEchoBand;

        if (targetDropped && audible && ((sourceDropped && proportional) || staysInMusicEcho))
            _echoMs += dtMs;
        else if (targetDropped)
            _echoMs = Math.Max(0, _echoMs - dtMs * 2); // одиночный такт музыки не сбрасывает проверку
        else
            _echoMs = 0;

        var echoDetected = _echoMs >= EchoReleaseMs;
        // Под приглушением эхо может ещё не успеть просесть вместе с музыкой: тогда
        // источник остаётся в полосе, снятой до duck, и тоже не должен рисоваться как голос.
        var staysInPreDuckBand = _ducking && _preDuckSourceInEchoBand && sourcePeak <= preDuckEchoBand;
        var sourceIsEchoNow = sourcePeak <= gatePeak ||
                              mirrorsTarget && sourcePeak <= mirrorGatePeak ||
                              staysInPreDuckBand ||
                              echoDetected;
        return new EchoReading(gatePeak, echoDetected, mirrorGatePeak, mirrorsTarget, sourceIsEchoNow);
    }

    /// <summary>
    /// Замечает источник, который повторяет музыку: равный пик или стабильное отношение.
    /// Это ловит эхо громче/тише цели и не путает его с голосом поверх музыки.
    /// </summary>
    private bool UpdateMirror(double dtMs)
    {
        var music = _musicEnvelope;
        var both = music >= MinTargetPeak && _sourceEnvelope >= MinSourcePeak;
        var equal = both &&
                    Math.Abs(_sourceEnvelope - music) <= Math.Max(0.015, music * MirrorEqTolerance);
        _mirrorEqMs = equal ? _mirrorEqMs + dtMs : Math.Max(0, _mirrorEqMs - dtMs * 2);

        var stable = false;
        if (both)
        {
            var ratio = _sourceEnvelope / Math.Max(music, 0.000001);
            if (ratio is >= MirrorMinRatio and <= MirrorMaxRatio)
            {
                if (_mirrorRatio <= 0) _mirrorRatio = ratio;
                var relative = Math.Abs(ratio - _mirrorRatio) / Math.Max(_mirrorRatio, 0.001);
                if (relative <= MirrorRatioTolerance)
                {
                    if (_mirrorRatioMs <= 0)
                    {
                        _mirrorTargetMin = music;
                        _mirrorTargetMax = music;
                    }
                    else
                    {
                        _mirrorTargetMin = Math.Min(_mirrorTargetMin, music);
                        _mirrorTargetMax = Math.Max(_mirrorTargetMax, music);
                    }
                    _mirrorRatioMs += dtMs;
                    _mirrorRatio += (ratio - _mirrorRatio) * Math.Min(1, dtMs / 500.0);
                    // Постоянный ровный сигнал может быть и голосом: зеркало по отношению
                    // засчитываем только когда музыка заметно меняется, как настоящая.
                    stable = _mirrorRatioMs >= MirrorRatioHoldMs &&
                             _mirrorTargetMax - _mirrorTargetMin >= 0.05;
                }
                else
                {
                    _mirrorRatioMs = Math.Max(0, _mirrorRatioMs - dtMs * 2);
                    _mirrorRatio += (ratio - _mirrorRatio) * Math.Min(1, dtMs / 2000.0);
                }
            }
            else
            {
                _mirrorRatioMs = Math.Max(0, _mirrorRatioMs - dtMs * 2);
            }
        }
        else
        {
            _mirrorRatioMs = Math.Max(0, _mirrorRatioMs - dtMs * 2);
        }

        if (!both && _mirrorRatioMs <= 0) _mirrorRatio = 0;
        return _mirrorEqMs >= MirrorEqHoldMs || stable;
    }

    private static double Follow(double previous, double value, double dtMs, double releaseMs)
    {
        if (value >= previous) return value;
        var decayed = previous * Math.Exp(-dtMs / Math.Max(1, releaseMs));
        return Math.Max(value, decayed);
    }
}
