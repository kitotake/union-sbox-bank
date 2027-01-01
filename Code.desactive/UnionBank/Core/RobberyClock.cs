using System;

namespace UnionBank;

public enum RobberyState { Available, InProgress, Cooldown }

/// <summary>Chronomètre d'un coffre. L'heure est fournie par l'hôte.</summary>
public sealed class RobberyClock
{
	double _startedAt, _endsAt, _cooldownUntil;
	bool _running;

	public RobberyState State( double now, double globalUntil ) =>
		_running ? RobberyState.InProgress
		: now < Math.Max( _cooldownUntil, globalUntil ) ? RobberyState.Cooldown
		: RobberyState.Available;

	public bool TryStart( double now, double duration, double globalUntil )
	{
		if ( duration <= 0 || State( now, globalUntil ) != RobberyState.Available ) return false;
		_running = true;
		_startedAt = now;
		_endsAt = now + duration;
		return true;
	}

	public float Progress( double now ) =>
		_running ? (float)Math.Clamp( (now - _startedAt) / (_endsAt - _startedAt), 0, 1 ) : 0f;
	public int Remaining( double now, double globalUntil ) =>
		(int)Math.Ceiling( Math.Max( 0, (_running ? _endsAt : Math.Max( _cooldownUntil, globalUntil )) - now ) );
	public bool IsDone( double now ) => _running && now >= _endsAt;

	/// <summary>Fin, réussie ou non : l'attente démarre dans les deux cas.</summary>
	public void Stop( double now, double cooldown )
	{
		if ( !_running ) return;
		_running = false;
		_cooldownUntil = now + Math.Max( 0, cooldown );
	}
}
